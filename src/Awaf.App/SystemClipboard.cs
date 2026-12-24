using System.Buffers.Binary;
using System.Text;
using Awaf.Core;

namespace Awaf.App;

/// <summary>Snapshot read from the system clipboard (real Windows clipboard or an in-memory test backend).</summary>
public sealed record ClipboardReadResult(
    bool Success,
    IReadOnlyList<string> Paths,
    bool Cut,
    bool HasContent,
    long Sequence)
{
    public bool HasFiles => Success && Paths.Count > 0;
    public static ClipboardReadResult Failed(long sequence = 0) => new(false, [], false, false, sequence);
    public static ClipboardReadResult Empty(long sequence = 0) => new(true, [], false, false, sequence);
}

/// <summary>
/// Backend seam behind <see cref="SystemClipboard"/>. Production uses <see cref="WindowsClipboardBackend"/>
/// (CF_HDROP + Preferred DropEffect + CF_UNICODETEXT); tests/headless/preview default to
/// <see cref="MemoryClipboardBackend"/> so they never touch the real OS clipboard.
/// </summary>
public interface ISystemClipboardBackend
{
    bool IsSupported { get; }
    long SequenceNumber { get; }
    ClipboardReadResult Read(int maxPaths = SystemClipboardData.MaxPaths);
    bool TryWrite(IReadOnlyList<string> paths, bool cut, out long sequence, out string message);
    bool TryClearIf(Func<ClipboardReadResult, bool> shouldClear, out long sequenceAfter, out string message);
}

/// <summary>
/// Pure, testable clipboard payload and path-normalization helpers shared by the Windows and in-memory backends.
/// </summary>
public static class SystemClipboardData
{
    public const int MaxPaths = ExternalDropPaths.MaxPaths;
    public const int DropFilesHeaderBytes = 20;
    public const uint DropEffectCopy = DragOutData.DropEffectCopy;
    public const uint DropEffectMove = DragOutData.DropEffectMove;

    public static byte[] BuildDropFilesBytes(IReadOnlyList<string>? paths) => DragOutData.BuildDropFilesBytes(paths);

    public static byte[] BuildPreferredDropEffectBytes(bool cut) =>
        DragOutData.BuildPreferredDropEffectBytes(PreferredEffectFor(cut));

    public static uint PreferredEffectFor(bool cut) => cut ? DropEffectMove : DropEffectCopy;

    /// <summary>True when the Preferred DropEffect payload carries the MOVE bit (cut); copy or invalid payloads are false.</summary>
    public static bool IsCutEffect(byte[]? bytes)
    {
        if (bytes is null || bytes.Length < 4) return false;
        return TryParsePreferredDropEffect(bytes, out bool cut) && cut;
    }

    /// <summary>Parses the little-endian DWORD Preferred DropEffect payload. Returns false when absent/too short.</summary>
    public static bool TryParsePreferredDropEffect(ReadOnlySpan<byte> bytes, out bool cut)
    {
        cut = false;
        if (bytes.Length < 4) return false;
        uint effect = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        cut = (effect & DropEffectMove) != 0;
        return true;
    }

    /// <summary>Builds CF_UNICODETEXT bytes: CRLF-separated full paths with a trailing UTF-16 NUL terminator.</summary>
    public static byte[] BuildTextBytes(IReadOnlyList<string>? paths)
    {
        if (paths is null || paths.Count == 0) return [];
        var list = new List<string>(paths.Count);
        foreach (string? path in paths)
        {
            if (string.IsNullOrEmpty(path) || path.IndexOf('\0') >= 0) continue;
            list.Add(path);
        }
        if (list.Count == 0) return [];
        string text = string.Join("\r\n", list);
        byte[] body = Encoding.Unicode.GetBytes(text);
        byte[] bytes = new byte[body.Length + 2];
        Buffer.BlockCopy(body, 0, bytes, 0, body.Length);
        return bytes;
    }

    /// <summary>
    /// Parses newline-separated text into real existing local file-system paths (line trims + optional surrounding
    /// quotes), rejecting virtual/missing/relative entries, de-duplicating case-insensitively and capping the list.
    /// </summary>
    public static string[] ParseTextPaths(string? text, int maxPaths = MaxPaths, Func<string, bool>? exists = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var lines = new List<string>();
        foreach (string rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = StripQuotes(rawLine.Trim());
            if (line.Length > 0) lines.Add(line);
        }
        return NormalizePaths(lines, exists, maxPaths);
    }

    /// <summary>
    /// Normalizes raw clipboard text/fallback paths: trims, removes surrounding quotes, rejects virtual/archive/
    /// library/recycle locations, namespace paths, relative paths, drive roots, missing paths, duplicates
    /// (case-insensitive) and caps at <see cref="MaxPaths"/>. <paramref name="exists"/> is a test seam; null probes
    /// the real file system.
    /// </summary>
    public static string[] NormalizePaths(IEnumerable<string?>? rawPaths, Func<string, bool>? exists = null, int maxPaths = MaxPaths) =>
        NormalizeCore(rawPaths, maxPaths, exists, requireExisting: true);

    /// <summary>
    /// Normalizes CF_HDROP/file-list paths without probing the file system: a clipboard file reference may have
    /// been deleted/moved since it was copied and paste should report it rather than silently drop it.
    /// Virtual/archive/library/recycle entries, namespace/relative paths, drive roots and duplicates are skipped.
    /// </summary>
    public static string[] NormalizeClipboardListPaths(IEnumerable<string?>? rawPaths, int maxPaths = MaxPaths) =>
        NormalizeCore(rawPaths, maxPaths, exists: null, requireExisting: false);

    static string[] NormalizeCore(IEnumerable<string?>? rawPaths, int maxPaths, Func<string, bool>? exists, bool requireExisting)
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
            string text = StripQuotes(raw.Trim());
            if (text.Length == 0 || text.IndexOf('\0') >= 0) continue;
            if (DragOutData.IsVirtualPath(text)) continue;
            if (OperatingSystem.IsWindows())
            {
                if (text.StartsWith("::", StringComparison.Ordinal)) continue;
                if (text.StartsWith(@"\\?\", StringComparison.Ordinal)) text = text[4..];
            }
            if (!Path.IsPathFullyQualified(text)) continue;
            if (!PathUtil.TryNormalize(text, null, out string normalized, out _)) continue;
            if (!Path.IsPathFullyQualified(normalized)) continue;
            if (DragOutData.IsVirtualPath(normalized) || PathUtil.IsDriveRoot(normalized)) continue;
            if (requireExisting)
            {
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
            }
            if (seen.Add(normalized)) result.Add(normalized);
        }
        return result.ToArray();
    }

    static string StripQuotes(string text)
    {
        if (text.Length < 2) return text;
        char first = text[0];
        char last = text[^1];
        if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
            return text[1..^1].Trim();
        return text;
    }
}

/// <summary>
/// Service wrapper around an <see cref="ISystemClipboardBackend"/> with safe no-throw calls and snapshot matching
/// used to conditionally clear the system clipboard (only when it still represents our cut/copy payload).
/// </summary>
public sealed class SystemClipboard
{
    readonly ISystemClipboardBackend _backend;

    public SystemClipboard(ISystemClipboardBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    public ISystemClipboardBackend Backend => _backend;

    public long SequenceNumber
    {
        get
        {
            try { return _backend.SequenceNumber; }
            catch { return 0; }
        }
    }

    public ClipboardReadResult Read()
    {
        try { return _backend.Read(SystemClipboardData.MaxPaths); }
        catch (Exception ex)
        {
            AppPaths.Log("system-clipboard-read", ex);
            return ClipboardReadResult.Failed();
        }
    }

    public bool TryWrite(IReadOnlyList<string> paths, bool cut, out long sequence, out string error)
    {
        sequence = 0;
        error = "";
        try { return _backend.TryWrite(paths, cut, out sequence, out error); }
        catch (Exception ex)
        {
            error = ex.Message;
            AppPaths.Log("system-clipboard-write", ex);
            return false;
        }
    }

    public bool TryClearIfMatches(long expectedSequence, IReadOnlyList<string> expectedPaths, bool expectedCut, out long sequenceAfter, out string error)
    {
        sequenceAfter = 0;
        error = "";
        try
        {
            return _backend.TryClearIf(
                current => Matches(current, expectedSequence, expectedPaths, expectedCut),
                out sequenceAfter,
                out error);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            AppPaths.Log("system-clipboard-clear", ex);
            return false;
        }
    }

    /// <summary>True when <paramref name="current"/> still represents the expected snapshot (sequence match or same paths + cut).</summary>
    public static bool Matches(ClipboardReadResult current, long expectedSequence, IReadOnlyList<string> expectedPaths, bool expectedCut)
    {
        if (!current.Success) return false;
        if (expectedSequence != 0 && current.Sequence == expectedSequence) return true;
        return current.HasFiles && current.Cut == expectedCut && SamePaths(current.Paths, expectedPaths);
    }

    public static bool SamePaths(IReadOnlyList<string>? a, IReadOnlyList<string>? b)
    {
        int countA = a?.Count ?? 0;
        int countB = b?.Count ?? 0;
        if (countA != countB) return false;
        for (int i = 0; i < countA; i++)
        {
            if (!string.Equals(a![i], b![i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    public static bool SameState(ClipboardState? a, ClipboardState? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        return a.Cut == b.Cut && SamePaths(a.Paths, b.Paths);
    }
}
