using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Pure, testable data helpers for external OLE drag-out to Windows Explorer: path selection (real
/// file-system paths only), CF_HDROP DROPFILES payload construction and Preferred DropEffect encoding.
/// Unlike drop-in import, drag-out follows the existing internal drag modifier convention: default move,
/// Ctrl = copy and Alt = link (shortcut); the Preferred DropEffect and DoDragDrop's initial effect use the same value.
/// </summary>
public static class DragOutData
{
    public const int MaxPaths = ExternalDropPaths.MaxPaths;
    public const int DropFilesHeaderBytes = 20;
    public const uint DropEffectNone = 0;
    public const uint DropEffectCopy = 1;
    public const uint DropEffectMove = 2;
    public const uint DropEffectLink = 4;
    public const uint AllowedDropEffects = DropEffectCopy | DropEffectMove;
    public const uint AllowedDropEffectsWithLink = DropEffectCopy | DropEffectMove | DropEffectLink;

    const uint GMEM_MOVEABLE = 0x0002;
    const uint GMEM_ZEROINIT = 0x0040;

    /// <summary>Preferred DropEffect for the current drag copy flag (Ctrl = copy, otherwise move).</summary>
    public static uint PreferredEffectFor(bool copy) => copy ? DropEffectCopy : DropEffectMove;

    /// <summary>
    /// Preferred DropEffect for drag-out: Alt = link/shortcut, otherwise Ctrl = copy and default move.
    /// Internal Alt drops create .lnk shortcuts deterministically. For external drag-out the LINK effect is offered
    /// through CF_HDROP/"Preferred DropEffect" for targets that support it; Windows Explorer/desktop currently
    /// reject DROPEFFECT_LINK for external CF_HDROP sources (returns DROPEFFECT_NONE), so Alt shortcuts are an
    /// internal-target feature (see the manual verification notes in the round report).
    /// </summary>
    public static uint PreferredEffectFor(bool copy, bool shortcut) =>
        shortcut ? DropEffectLink : PreferredEffectFor(copy);

    /// <summary>Allowed OLE drop effects matching a preferred effect (LINK is only offered for shortcut drags).</summary>
    public static uint AllowedEffectsFor(uint preferredEffect) =>
        (preferredEffect & DropEffectLink) != 0 ? AllowedDropEffectsWithLink : AllowedDropEffects;

    /// <summary>True for Awaf/archive/library/recycle virtual locations and shell-only namespace paths.</summary>
    public static bool IsVirtualPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string text = path.Trim();
        if (text.StartsWith("awaf://", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.StartsWith("::", StringComparison.Ordinal)) return true;
        if (text.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return true;
        return Locations.IsHome(text) ||
               Locations.IsRecycle(text) ||
               Locations.TryGetLibraryId(text, out _) ||
               Locations.TryParseArchiveChain(text, out _) ||
               Locations.TryParseRecycleItemLocation(text, out _);
    }

    /// <summary>
    /// Selects drag-out paths from raw entry paths. Rejects virtual/archive/library/recycle locations,
    /// relative paths, drive roots, duplicates (case-insensitive) and missing/non-file-system entries.
    /// <paramref name="exists"/> is a test seam; null checks the real file system.
    /// </summary>
    public static string[] SelectPaths(IEnumerable<string?>? rawPaths, Func<string, bool>? exists = null, int maxPaths = MaxPaths)
    {
        if (rawPaths is null) return [];
        int cap = Math.Clamp(maxPaths, 0, MaxPaths);
        if (cap == 0) return [];
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? raw in rawPaths)
        {
            if (result.Count >= cap) break;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string text = raw.Trim();
            if (text.Length == 0 || text.IndexOf('\0') >= 0) continue;
            if (IsVirtualPath(text)) continue;
            if (OperatingSystem.IsWindows())
            {
                if (text.StartsWith("::", StringComparison.Ordinal)) continue;
                if (text.StartsWith(@"\\?\", StringComparison.Ordinal)) text = text[4..];
            }
            if (!Path.IsPathFullyQualified(text)) continue;
            if (!PathUtil.TryNormalize(text, null, out string normalized, out _)) continue;
            if (!Path.IsPathFullyQualified(normalized)) continue;
            if (IsVirtualPath(normalized)) continue;
            if (PathUtil.IsDriveRoot(normalized)) continue;
            bool present;
            try
            {
                present = exists is null ? PathUtil.Exists(normalized) : exists(normalized);
            }
            catch
            {
                present = false;
            }
            if (!present) continue;
            if (seen.Add(normalized)) result.Add(normalized);
        }
        return result.ToArray();
    }

    /// <summary>Selects drag-out paths from entries using the real file system as the existence probe.</summary>
    public static string[] SelectPaths(IEnumerable<FileEntry>? entries, Func<string, bool>? exists = null, int maxPaths = MaxPaths)
    {
        if (entries is null) return [];
        var raw = new List<string?>();
        foreach (var entry in entries)
        {
            if (entry is null) continue;
            raw.Add(entry.Path);
        }
        return SelectPaths(raw, exists, maxPaths);
    }

    /// <summary>
    /// Builds a CF_HDROP payload: DROPFILES header (pFiles = 20, fWide = TRUE) followed by a
    /// double-null-terminated UTF-16LE path list. Returns an empty array when no path is usable.
    /// </summary>
    public static byte[] BuildDropFilesBytes(IReadOnlyList<string>? paths)
    {
        if (paths is null || paths.Count == 0) return [];
        var list = new List<string>(paths.Count);
        foreach (string? path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0) continue;
            list.Add(path);
        }
        if (list.Count == 0) return [];
        int payloadChars = 1;
        foreach (string path in list) payloadChars += path.Length + 1;
        byte[] bytes = new byte[DropFilesHeaderBytes + payloadChars * sizeof(char)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0, 4), DropFilesHeaderBytes);
        // pt.x = 0, pt.y = 0, fNC = FALSE (bytes 4..15 stay zero)
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16, 4), 1); // fWide = TRUE
        int offset = DropFilesHeaderBytes;
        foreach (string path in list)
        {
            offset += Encoding.Unicode.GetBytes(path.AsSpan(), bytes.AsSpan(offset));
            offset += 2; // each path is null-terminated
        }
        // The final list terminator (2 bytes) is already zero from the fresh array.
        return bytes;
    }

    /// <summary>Builds the 4-byte Preferred DropEffect payload (little-endian DROPEFFECT DWORD).</summary>
    public static byte[] BuildPreferredDropEffectBytes(uint effect)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, effect);
        return bytes;
    }

    /// <summary>
    /// Allocates a real HDROP (global memory containing the DROPFILES payload) for the given paths.
    /// Ownership transfers to the caller (DragFinish or GlobalFree); returns zero on failure or empty input.
    /// </summary>
    public static IntPtr AllocDropFiles(IReadOnlyList<string>? paths)
    {
        if (!OperatingSystem.IsWindows()) return IntPtr.Zero;
        byte[] bytes = BuildDropFilesBytes(paths);
        if (bytes.Length == 0) return IntPtr.Zero;
        IntPtr hGlobal = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, (UIntPtr)(uint)bytes.Length);
        if (hGlobal == IntPtr.Zero) return IntPtr.Zero;
        IntPtr ptr = GlobalLock(hGlobal);
        if (ptr == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return IntPtr.Zero;
        }
        try
        {
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
        }
        catch
        {
            GlobalUnlock(hGlobal);
            GlobalFree(hGlobal);
            return IntPtr.Zero;
        }
        GlobalUnlock(hGlobal);
        return hGlobal;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr GlobalFree(IntPtr hMem);
}
