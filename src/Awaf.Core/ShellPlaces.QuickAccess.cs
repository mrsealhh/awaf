using System.Runtime.InteropServices;

namespace Awaf.Core;

public sealed record WindowsQuickAccessItem(string Name, string Path, bool IsDirectory);

public static partial class ShellPlaces
{
    const string QuickAccessShellPath = "shell:::{679f85cb-0220-4080-b29b-5540cc05aab6}";
    const long QuickAccessCacheTtlMs = 60_000;

    static readonly object s_quickAccessGate = new();
    static IReadOnlyList<WindowsQuickAccessItem> s_quickAccessCache = [];
    static long s_quickAccessFetchedAt;

    /// <summary>
    /// Pinned folders and files from Windows File Explorer's Quick Access (the Home folder namespace). Uses raw shell
    /// PIDL traversal (no runtime COM interop) so it works in NativeAOT builds; failures simply yield an empty list.
    /// </summary>
    public static IReadOnlyList<WindowsQuickAccessItem> GetWindowsQuickAccessPins()
    {
        if (!OperatingSystem.IsWindows()) return [];
        long now = Environment.TickCount64;
        lock (s_quickAccessGate)
        {
            if (s_quickAccessFetchedAt != 0 && now - s_quickAccessFetchedAt < QuickAccessCacheTtlMs)
                return s_quickAccessCache;
        }
        var items = ReadWindowsQuickAccessPins();
        lock (s_quickAccessGate)
        {
            s_quickAccessCache = items;
            s_quickAccessFetchedAt = now;
        }
        return items;
    }

    public static void InvalidateWindowsQuickAccessCache()
    {
        lock (s_quickAccessGate)
        {
            s_quickAccessCache = [];
            s_quickAccessFetchedAt = 0;
        }
        InvalidateQuickPlacesCache();
    }

    /// <summary>Merges Windows Quick Access pins ahead of Awaf's canonical known folders, de-duplicating by path.</summary>
    public static IReadOnlyList<QuickPlace> BuildQuickPlaces(IReadOnlyList<QuickPlace> defaults, IReadOnlyList<WindowsQuickAccessItem> windowsPins)
    {
        var result = new List<QuickPlace>(defaults.Count + windowsPins.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var defaultByPath = new Dictionary<string, QuickPlace>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in defaults)
        {
            string key = NormalizeQuickPath(place.Path);
            if (key.Length > 0 && !defaultByPath.ContainsKey(key))
                defaultByPath[key] = place with { Path = key };
        }
        int seq = 0;
        foreach (var pin in windowsPins)
        {
            string path = NormalizeQuickPath(pin.Path);
            if (path.Length == 0 || string.IsNullOrWhiteSpace(pin.Name)) continue;
            if (!seen.Add(path)) continue;
            if (defaultByPath.TryGetValue(path, out var canonical))
            {
                // Desktop / Downloads / Documents / Pictures keep their canonical id, label and icon even when
                // Windows Explorer lists them in Quick Access before custom pins.
                result.Add(canonical);
                continue;
            }
            string name = pin.Name.Trim();
            var (icon, accent) = VisualForPinnedPath(path, pin.IsDirectory);
            result.Add(new QuickPlace("winqa-" + seq, name, path, icon, accent));
            seq++;
        }
        foreach (var place in defaults)
        {
            string path = NormalizeQuickPath(place.Path);
            if (path.Length == 0 || !seen.Add(path)) continue;
            result.Add(place with { Path = path });
        }
        return result;
    }

    static string NormalizeQuickPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string p = path.Trim();
        if (p.StartsWith("::", StringComparison.Ordinal)) return "";
        if (!Path.IsPathFullyQualified(p)) return "";
        try { p = Path.GetFullPath(p); } catch { }
        try { p = Path.TrimEndingDirectorySeparator(p); } catch { }
        return p;
    }

    static (string IconKey, string AccentKey) VisualForPinnedPath(string path, bool isDirectory)
    {
        if (isDirectory || Directory.Exists(path)) return ("folder", "sky");
        var kind = FileClassifier.Classify(Path.GetFileName(path), false);
        return kind switch
        {
            FileKind.Image => ("image", "violet"),
            FileKind.Video => ("video", "orange"),
            FileKind.Audio => ("audio", "rose"),
            FileKind.Code or FileKind.Config => ("code", "azure"),
            FileKind.Archive => ("extensions", "amber"),
            FileKind.Executable or FileKind.Shortcut => ("orbit", "indigo"),
            _ => ("document", "amber"),
        };
    }

    static unsafe IReadOnlyList<WindowsQuickAccessItem> ReadWindowsQuickAccessPins()
    {
        var items = new List<WindowsQuickAccessItem>();
        IntPtr root = IntPtr.Zero, shellFolder = IntPtr.Zero, enumerator = IntPtr.Zero;
        try
        {
            int hr = SHParseDisplayName(QuickAccessShellPath, IntPtr.Zero, out root, 0, out _);
            if (hr < 0 || root == IntPtr.Zero) return items;
            Guid iid = IID_IShellFolder;
            hr = SHBindToObject(IntPtr.Zero, root, IntPtr.Zero, ref iid, out shellFolder);
            if (hr < 0 || shellFolder == IntPtr.Zero) return items;
            hr = EnumShellObjects(shellFolder, SHCONTF_FOLDERS | SHCONTF_NONFOLDERS, out enumerator);
            if (hr < 0 || enumerator == IntPtr.Zero) return items;

            while (items.Count < 128)
            {
                int nhr = NextShellItem(enumerator, out IntPtr child, out uint fetched);
                if (nhr < 0 || fetched == 0 || child == IntPtr.Zero) break;
                try
                {
                    IntPtr absolute = ILCombine(root, child);
                    if (absolute == IntPtr.Zero) continue;
                    try
                    {
                        string? path = ShellNameFromPidl(absolute, SIGDN_FILESYSPATH);
                        path = NormalizeQuickPath(path);
                        if (path.Length == 0) continue; // skip virtual entries such as This PC
                        string name = ShellNameFromPidl(absolute, SIGDN_NORMALDISPLAY) ?? "";
                        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(path);
                        bool isDir = Directory.Exists(path);
                        items.Add(new WindowsQuickAccessItem(name, path, isDir));
                    }
                    finally { ILFree(absolute); }
                }
                finally { ILFree(child); }
            }
            return items;
        }
        catch
        {
            return [];
        }
        finally
        {
            if (enumerator != IntPtr.Zero) ReleaseCom(enumerator);
            if (shellFolder != IntPtr.Zero) ReleaseCom(shellFolder);
            if (root != IntPtr.Zero) ILFree(root);
        }
    }

    // ---- Minimal raw shell COM / PIDL interop (NativeAOT-safe, no runtime COM binding) -----------------

    const uint SHCONTF_FOLDERS = 0x20;
    const uint SHCONTF_NONFOLDERS = 0x40;
    const uint SIGDN_NORMALDISPLAY = 0x00000000;
    const uint SIGDN_FILESYSPATH = 0x80058000;

    static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHBindToObject(IntPtr psf, IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr ppv);

    [LibraryImport("shell32.dll")]
    private static partial IntPtr ILCombine(IntPtr pidl1, IntPtr pidl2);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(IntPtr pidl);

    [LibraryImport("shell32.dll")]
    private static partial int SHGetNameFromIDList(IntPtr pidl, uint sigdnName, out IntPtr ppszName);

    static unsafe void ReleaseCom(IntPtr obj)
    {
        if (obj == IntPtr.Zero) return;
        try
        {
            var vtbl = *(IntPtr**)obj;
            var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
            release(obj);
        }
        catch { }
    }

    static unsafe int EnumShellObjects(IntPtr shellFolder, uint flags, out IntPtr enumerator)
    {
        var vtbl = *(IntPtr**)shellFolder;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr*, int>)vtbl[4];
        IntPtr result = IntPtr.Zero;
        int hr = fn(shellFolder, IntPtr.Zero, flags, &result);
        enumerator = result;
        return hr;
    }

    static unsafe int NextShellItem(IntPtr enumerator, out IntPtr pidl, out uint fetched)
    {
        var vtbl = *(IntPtr**)enumerator;
        var fn = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, uint*, int>)vtbl[3];
        IntPtr item = IntPtr.Zero;
        uint count = 0;
        int hr = fn(enumerator, 1, &item, &count);
        pidl = item;
        fetched = count;
        return hr;
    }

    static string? ShellNameFromPidl(IntPtr pidl, uint form)
    {
        if (SHGetNameFromIDList(pidl, form, out IntPtr ptr) < 0 || ptr == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(ptr); }
        finally { Marshal.FreeCoTaskMem(ptr); }
    }
}
