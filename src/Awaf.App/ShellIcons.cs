using System.Globalization;
using System.Runtime.InteropServices;
using Awaf.Core;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Svg;
using AwAUI.UI;

namespace Awaf.App;

internal sealed record ShellIconRequest(string Key, string Path, uint Attributes, bool UseFileAttributes, int Size);

internal sealed record ShellIconPixels(int Width, int Height, byte[] Rgba, long? EstimatedBytes = null);

/// <summary>Three-state cache lookup used by the non-blocking UI path (Missing means "enqueue a background resolve").</summary>
internal enum ShellIconLookup
{
    Missing,
    Cached,
    Failed,
    /// <summary>Recently evicted under cache pressure: render the glyph fallback without re-queueing the key.</summary>
    Suppressed,
}

public readonly record struct ShellIconInfo(ImageSource Source, int Width, int Height, string Key, long EstimatedBytes, Bitmap? Bitmap = null);

public readonly record struct ShellIconCacheStats(
    int Count,
    long EstimatedBytes,
    int Hits,
    int Misses,
    int Evictions,
    int Failures,
    int Resolved);

/// <summary>
/// Bounded LRU cache of real Windows Shell icons (HICON -> RGBA bitmap -> AwAUI ImageSource).
/// Uses only P/Invoke (NativeAOT safe) and always releases HICON/GDI handles; every failure or
/// non-Windows/headless path falls back to the built-in SVG glyphs by returning null.
/// </summary>
public static class ShellIconService
{
    public const int MaxEntries = MemoryBudget.ShellIconMaxEntries;
    public const long MaxEstimatedBytes = MemoryBudget.ShellIconMaxBytes;
    public const int SmallSize = 16;
    public const int LargeSize = 32;
    public const long DefaultEntryOverhead = 256;

    const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

    static readonly object s_gate = new();
    static readonly Dictionary<string, LinkedListNode<CacheEntry>> s_cache = new(StringComparer.Ordinal);
    static readonly LinkedList<CacheEntry> s_lru = new();
    static readonly HashSet<string> s_failed = new(StringComparer.Ordinal);
    static readonly Queue<string> s_failedOrder = new();
    // Keys evicted by insertion pressure stay suppressed until the next explicit cache reset or navigation. Without
    // this, a working set larger than the cache budget (for example both dual panes open with many file types) would
    // re-request evicted icons on every rebuild, evicting another visible icon each time: an endless LRU/glyph flicker.
    static readonly HashSet<string> s_suppressed = new(StringComparer.Ordinal);
    const int MaxFailedEntries = 2048;
    const int MaxSuppressedEntries = 8192;
    static long s_bytes;
    static int s_hits;
    static int s_misses;
    static int s_evictions;
    static int s_failures;
    static int s_resolved;
    static long s_version;
    static int s_maxEntries = MaxEntries;
    static long s_maxBytes = MaxEstimatedBytes;

    /// <summary>Monotonic cache version; bumped whenever an entry is added or the cache is cleared (diagnostics/tests).</summary>
    public static long Version => Interlocked.Read(ref s_version);

    /// <summary>Active shell-icon entry cap (changes with the solid/styled memory profile).</summary>
    public static int CurrentMaxEntries { get { lock (s_gate) return s_maxEntries; } }

    /// <summary>Active shell-icon estimated-byte cap (changes with the solid/styled memory profile).</summary>
    public static long CurrentMaxBytes { get { lock (s_gate) return s_maxBytes; } }

    /// <summary>Number of cache-pressure suppressed keys (diagnostics/tests).</summary>
    internal static int SuppressedCount { get { lock (s_gate) return s_suppressed.Count; } }

    /// <summary>Allows suppressed keys to be requested again on navigation or an explicit icon reset.</summary>
    internal static void ResetEvictionSuppression()
    {
        lock (s_gate) s_suppressed.Clear();
    }

    sealed class CacheEntry(ShellIconInfo info)
    {
        public ShellIconInfo Info { get; } = info;
        public string Key => Info.Key;
    }

    /// <summary>Test seam: synthesizes icon pixels without touching Win32; null uses the native Shell resolver.</summary>
    internal static Func<ShellIconRequest, ShellIconPixels?>? ResolverOverride { get; set; }

    public static ShellIconCacheStats Stats
    {
        get
        {
            lock (s_gate)
                return new ShellIconCacheStats(s_cache.Count, s_bytes, s_hits, s_misses, s_evictions, s_failures, s_resolved);
        }
    }

    public static bool IsSupported => OperatingSystem.IsWindows();

    public static ImageSource? GetIconForPath(string? path, bool large = false) =>
        TryGetIconForPath(path, large, out var info) ? info.Source : null;

    public static bool TryGetIconForPath(string? path, bool large, out ShellIconInfo info)
    {
        info = default;
        var request = BuildPathRequest(path, large);
        return request is not null && Resolve(request, out info);
    }

    public static ImageSource? GetIconForExtension(string? extension, bool isDirectory = false, bool large = false)
    {
        var request = isDirectory ? BuildDirectoryRequest(large) : BuildExtensionRequest(extension, large);
        return Resolve(request, out var info) ? info.Source : null;
    }

    public static ImageSource? GetIconForEntry(FileEntry entry, bool large = false)
    {
        var request = BuildEntryRequest(entry, large);
        return request is not null && Resolve(request, out var info) ? info.Source : null;
    }

    /// <summary>Clears the cache, releases cached bitmaps/ImageSources and resets counters.</summary>
    public static void ClearCache()
    {
        List<CacheEntry> entries;
        lock (s_gate)
        {
            entries = s_lru.ToList();
            s_lru.Clear();
            s_cache.Clear();
            s_failed.Clear();
            s_failedOrder.Clear();
            s_suppressed.Clear();
            s_bytes = 0;
            s_hits = 0;
            s_misses = 0;
            s_evictions = 0;
            s_failures = 0;
            s_resolved = 0;
        }
        foreach (var entry in entries) Release(entry.Info);
        Interlocked.Increment(ref s_version);
    }

    /// <summary>
    /// Cache-only lookup: never touches Win32 or blocks. Cached hits refresh the LRU; Failed means the key already
    /// failed and should not be retried; Missing tells the UI to request background resolution.
    /// </summary>
    internal static ShellIconLookup Lookup(ShellIconRequest request, out ShellIconInfo info)
    {
        info = default;
        lock (s_gate)
        {
            if (s_cache.TryGetValue(request.Key, out var cached))
            {
                s_hits++;
                s_lru.Remove(cached);
                s_lru.AddFirst(cached);
                info = cached.Value.Info;
                return ShellIconLookup.Cached;
            }
            if (s_failed.Contains(request.Key))
                return ShellIconLookup.Failed;
            if (s_suppressed.Contains(request.Key))
                return ShellIconLookup.Suppressed;
            return ShellIconLookup.Missing;
        }
    }

    /// <summary>Background/blocking resolve entry point for the async loader (same cache, LRU and failure semantics).</summary>
    internal static bool ResolveRequest(ShellIconRequest request, out ShellIconInfo info) => Resolve(request, out info);

    /// <summary>Builds the request the UI uses for an entry, including the Recycle Bin's original-name extension mapping.</summary>
    internal static ShellIconRequest BuildStoreEntryRequest(AwafStore store, FileEntry entry, bool large)
    {
        if (store.IsRecycleView && store.RecycleEntryForPath(entry.Path) is { } recycle)
            return recycle.IsDirectory ? BuildDirectoryRequest(large) : BuildExtensionRequest(Path.GetExtension(recycle.Name), large);
        return BuildEntryRequest(entry, large);
    }

    /// <summary>
    /// Evicts least-recently-used entries until the cache fits the requested bounds and resets the failure cache.
    /// Evicted entries are detached from the cache without disposing their bitmaps: visible UI nodes may still hold
    /// the ImageSource, so ownership passes to the GC/finalizer instead of invalidating an on-screen icon.
    /// </summary>
    public static void TrimCache(int maxEntries = MaxEntries, long maxBytes = MaxEstimatedBytes)
    {
        if (maxEntries < 0) maxEntries = 0;
        if (maxBytes < 0) maxBytes = 0;
        lock (s_gate)
        {
            DetachToFitLocked(maxEntries, maxBytes);
            s_failed.Clear();
            s_failedOrder.Clear();
            s_suppressed.Clear();
        }
    }

    /// <summary>
    /// Applies a solid/styled memory profile to the cache. Shrinking detaches least-recently-used entries without
    /// disposing caller-visible bitmaps; growing only raises the caps so the cache refills lazily.
    /// </summary>
    public static void ConfigureBudget(int maxEntries, long maxBytes)
    {
        if (maxEntries < 1) maxEntries = 1;
        if (maxBytes < 0) maxBytes = 0;
        lock (s_gate)
        {
            s_maxEntries = maxEntries;
            s_maxBytes = maxBytes;
            DetachToFitLocked(s_maxEntries, s_maxBytes);
            s_suppressed.Clear();
        }
    }

    static void DetachToFitLocked(int maxEntries, long maxBytes)
    {
        int evicted = 0;
        while ((s_cache.Count > maxEntries || s_bytes > maxBytes) && s_lru.Last is { } tail)
        {
            var entry = tail.Value;
            s_lru.RemoveLast();
            if (s_cache.TryGetValue(entry.Key, out var node) && ReferenceEquals(node, tail))
                s_cache.Remove(entry.Key);
            s_bytes -= entry.Info.EstimatedBytes;
            s_evictions++;
            evicted++;
        }
        if (s_bytes < 0) s_bytes = 0;
        if (evicted > 0) Interlocked.Increment(ref s_version);
    }

    internal static ShellIconRequest BuildEntryRequest(FileEntry entry, bool large)
    {
        string path = entry.Path ?? "";
        int size = large ? LargeSize : SmallSize;
        if (entry.IsDirectory)
        {
            // Directory entries already carry IsDirectory, so avoid Directory.Exists on the UI thread for every row.
            // Drive roots are the only directories with a distinct Shell icon; cheap shape check avoids Path.GetFullPath per row.
            if (!IsVirtualPath(path) && (path.Length is 2 or 3) && path[1] == ':' && PathUtil.IsDriveRoot(path))
            {
                try
                {
                    string full = Path.GetFullPath(path);
                    string root = Path.GetPathRoot(full) ?? "";
                    string trimmedFull = Path.TrimEndingDirectorySeparator(full);
                    string trimmedRoot = Path.TrimEndingDirectorySeparator(root);
                    if (root.Length > 0 && string.Equals(trimmedFull, trimmedRoot, StringComparison.OrdinalIgnoreCase))
                        return new ShellIconRequest($"drive:{trimmedFull.ToLowerInvariant()}@{size}", full, FILE_ATTRIBUTE_DIRECTORY, false, size);
                }
                catch
                {
                    // Fall through to the shared folder icon request.
                }
            }
            return BuildDirectoryRequest(large);
        }
        // Only shell-special real files need per-path resolution; only stat those (the 99% extension path never touches disk).
        string ext = Path.GetExtension(path);
        if (!IsVirtualPath(path) && IsRealPathExtension(ext) && File.Exists(path))
        {
            if (BuildPathRequest(path, large) is { } fileRequest) return fileRequest;
        }
        return BuildExtensionRequest(entry.Extension, large);
    }

    internal static ShellIconRequest? BuildPathRequest(string? rawPath, bool large)
    {
        string path = (rawPath ?? "").Trim();
        if (path.Length == 0 || IsVirtualPath(path)) return null;
        int size = large ? LargeSize : SmallSize;
        try
        {
            if (Directory.Exists(path))
            {
                string full = Path.GetFullPath(path);
                string root = Path.GetPathRoot(full) ?? "";
                string trimmedFull = Path.TrimEndingDirectorySeparator(full);
                string trimmedRoot = Path.TrimEndingDirectorySeparator(root);
                if (root.Length > 0 && string.Equals(trimmedFull, trimmedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    string driveKey = trimmedFull.ToLowerInvariant();
                    return new ShellIconRequest($"drive:{driveKey}@{size}", full, FILE_ATTRIBUTE_DIRECTORY, false, size);
                }
                return BuildDirectoryRequest(large);
            }
            if (File.Exists(path))
            {
                string full = Path.GetFullPath(path);
                string ext = Path.GetExtension(full).ToLowerInvariant();
                if (!IsRealPathExtension(ext))
                    return BuildExtensionRequest(ext, large);
                long ticks = 0;
                long length = 0;
                try
                {
                    var info = new FileInfo(full);
                    ticks = info.LastWriteTimeUtc.Ticks;
                    length = info.Length;
                }
                catch { }
                return new ShellIconRequest($"file:{full.ToLowerInvariant()}|{ticks}|{length}@{size}", full, FILE_ATTRIBUTE_NORMAL, false, size);
            }
            if (path.EndsWith('\\') || path.EndsWith('/'))
                return BuildDirectoryRequest(large);
            return BuildExtensionRequest(Path.GetExtension(path), large);
        }
        catch
        {
            return BuildDirectoryRequest(large);
        }
    }

    static bool IsVirtualPath(string path) => path.StartsWith("awaf://", StringComparison.OrdinalIgnoreCase);

    static bool IsRealPathExtension(string? extension) => extension?.ToLowerInvariant() switch
    {
        ".exe" or ".lnk" or ".ico" or ".cur" or ".url" or ".msi" or ".scr" or ".cpl" or ".appref-ms" => true,
        _ => false,
    };

    static string NormalizeExtension(string? extension)
    {
        string ext = (extension ?? "").Trim().ToLowerInvariant();
        if (ext.Length == 0) return "";
        if (!ext.StartsWith('.')) ext = "." + ext;
        if (ext.Length > 32) return "";
        foreach (char c in ext.AsSpan(1))
            if (!(char.IsLetterOrDigit(c) || c is '.' or '_' or '-')) return "";
        return ext;
    }

    static ShellIconRequest BuildDirectoryRequest(bool large)
    {
        int size = large ? LargeSize : SmallSize;
        return new ShellIconRequest($"dir@{size}", "folder", FILE_ATTRIBUTE_DIRECTORY, true, size);
    }

    static ShellIconRequest BuildExtensionRequest(string? extension, bool large)
    {
        int size = large ? LargeSize : SmallSize;
        string ext = NormalizeExtension(extension);
        string fakeName = ext.Length > 1 ? "file" + ext : "file";
        return new ShellIconRequest($"ext:{ext}@{size}", fakeName, FILE_ATTRIBUTE_NORMAL, true, size);
    }

    static bool Resolve(ShellIconRequest request, out ShellIconInfo info)
    {
        info = default;
        lock (s_gate)
        {
            if (s_cache.TryGetValue(request.Key, out var cached))
            {
                s_hits++;
                s_lru.Remove(cached);
                s_lru.AddFirst(cached);
                info = cached.Value.Info;
                return true;
            }
            if (s_failed.Contains(request.Key))
            {
                s_failures++;
                return false;
            }
        }

        ShellIconPixels? pixels = null;
        try
        {
            pixels = ResolverOverride is { } resolver ? resolver(request) : ShellIconNative.Resolve(request);
        }
        catch
        {
            pixels = null;
        }

        lock (s_gate)
        {
            if (s_cache.TryGetValue(request.Key, out var existing))
            {
                s_hits++;
                s_lru.Remove(existing);
                s_lru.AddFirst(existing);
                info = existing.Value.Info;
                return true;
            }
            s_misses++;
            if (pixels is null || !TryCreateInfo(request.Key, pixels, out var created))
            {
                MarkFailedLocked(request.Key);
                s_failures++;
                return false;
            }
            s_resolved++;
            long estimated = created.EstimatedBytes;
            if (estimated > s_maxBytes)
            {
                Release(created);
                MarkFailedLocked(request.Key);
                s_failures++;
                return false;
            }

            s_suppressed.Remove(request.Key);
            var entry = new CacheEntry(created);
            var node = s_lru.AddFirst(entry);
            s_cache[request.Key] = node;
            s_bytes += estimated;
            s_version++;
            EvictLocked();
            info = created;
            return true;
        }
    }

    static bool TryCreateInfo(string key, ShellIconPixels pixels, out ShellIconInfo info)
    {
        info = default;
        int width = pixels.Width;
        int height = pixels.Height;
        if (width <= 0 || height <= 0 || width > 256 || height > 256) return false;
        long expected = (long)width * height * 4;
        if (pixels.Rgba is null || pixels.Rgba.Length < expected) return false;
        var rgba = pixels.Rgba.Length == expected ? pixels.Rgba : pixels.Rgba.AsSpan(0, (int)expected).ToArray();
        Bitmap? bitmap = null;
        ImageSource? source = null;
        try
        {
            bitmap = Bitmap.FromRgbaUnpremultiplied(rgba, new PixelSize(width, height), PixelFormat.Rgba8888);
            source = ImageSource.FromBitmap(bitmap);
            long bytes = pixels.EstimatedBytes ?? (expected + DefaultEntryOverhead);
            info = new ShellIconInfo(source, width, height, key, Math.Max(1, bytes), bitmap);
            return true;
        }
        catch
        {
            try { if (source is IDisposable disposable) disposable.Dispose(); } catch { }
            try { bitmap?.Dispose(); } catch { }
            return false;
        }
    }

    static void EvictLocked()
    {
        while ((s_lru.Count > s_maxEntries || s_bytes > s_maxBytes) && s_lru.Last is { } tail)
        {
            var entry = tail.Value;
            s_lru.RemoveLast();
            if (s_cache.TryGetValue(entry.Key, out var node) && ReferenceEquals(node, tail))
                s_cache.Remove(entry.Key);
            s_bytes -= entry.Info.EstimatedBytes;
            s_evictions++;
            SuppressLocked(entry.Key);
            // Ownership of evicted entries passes to the GC/finalizer (same contract as TrimCache): visible UI nodes
            // may still hold the ImageSource, so disposing here would blank an icon that is currently on screen.
        }
        if (s_bytes < 0) s_bytes = 0;
    }

    static void SuppressLocked(string key)
    {
        if (s_suppressed.Count >= MaxSuppressedEntries) s_suppressed.Clear();
        s_suppressed.Add(key);
    }

    static void MarkFailedLocked(string key)
    {
        if (!s_failed.Add(key)) return;
        s_failedOrder.Enqueue(key);
        while (s_failedOrder.Count > MaxFailedEntries)
        {
            string oldest = s_failedOrder.Dequeue();
            if (s_failed.Remove(oldest)) SuppressLocked(oldest);
        }
    }

    static void Release(ShellIconInfo info)
    {
        if (info.Source is IDisposable sourceDisposable)
        {
            try { sourceDisposable.Dispose(); } catch { }
        }
        if (info.Bitmap is { } bitmap && !bitmap.IsDisposed)
        {
            try { bitmap.Dispose(); } catch { }
        }
    }
}

/// <summary>Native Win32 SHGetFileInfo + HICON -> RGBA extraction. All handles are released in finally blocks.</summary>
internal static class ShellIconNative
{
    const uint SHGFI_ICON = 0x000000100;
    const uint SHGFI_LARGEICON = 0x000000000;
    const uint SHGFI_SMALLICON = 0x000000001;
    const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    const int SHFILEINFO_BUFFER_BYTES = 1024;
    const uint BI_RGB = 0;

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, IntPtr psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);

    [DllImport("gdi32.dll", SetLastError = true)]
    static extern bool DeleteObject(IntPtr hObject);

    internal static ShellIconPixels? Resolve(ShellIconRequest request)
    {
        if (!OperatingSystem.IsWindows()) return null;
        IntPtr hIcon = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        try
        {
            buffer = Marshal.AllocHGlobal(SHFILEINFO_BUFFER_BYTES);
            Marshal.Copy(new byte[SHFILEINFO_BUFFER_BYTES], 0, buffer, SHFILEINFO_BUFFER_BYTES);
            uint flags = SHGFI_ICON | (request.Size >= ShellIconService.LargeSize ? SHGFI_LARGEICON : SHGFI_SMALLICON);
            if (request.UseFileAttributes) flags |= SHGFI_USEFILEATTRIBUTES;
            IntPtr result = SHGetFileInfoW(request.Path, request.Attributes, buffer, SHFILEINFO_BUFFER_BYTES, flags);
            if (result == IntPtr.Zero) return null;
            hIcon = Marshal.ReadIntPtr(buffer, 0);
            if (hIcon == IntPtr.Zero) return null;
            return ExtractPixels(hIcon);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcon != IntPtr.Zero)
            {
                try { DestroyIcon(hIcon); } catch { }
            }
            if (buffer != IntPtr.Zero)
            {
                try { Marshal.FreeHGlobal(buffer); } catch { }
            }
        }
    }

    static ShellIconPixels? ExtractPixels(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out ICONINFO iconInfo)) return null;
        try
        {
            if (iconInfo.hbmColor != IntPtr.Zero)
            {
                if (GetObject(iconInfo.hbmColor, Marshal.SizeOf<BITMAP>(), out BITMAP bitmap) == 0) return null;
                int width = bitmap.bmWidth;
                int height = bitmap.bmHeight;
                if (width <= 0 || height <= 0 || width > 256 || height > 256) return null;

                byte[]? color = GetDib32(iconInfo.hbmColor, width, height);
                if (color is null) return null;
                bool hasAlpha = false;
                for (int i = 3; i < color.Length; i += 4)
                {
                    if (color[i] != 0) { hasAlpha = true; break; }
                }

                byte[]? mask = null;
                if (!hasAlpha && iconInfo.hbmMask != IntPtr.Zero && bitmap.bmBitsPixel <= 24)
                    mask = GetDib32(iconInfo.hbmMask, width, height);

                byte[] rgba = new byte[width * height * 4];
                for (int i = 0, p = 0; i < rgba.Length; i += 4, p += 4)
                {
                    byte b = color[p];
                    byte g = color[p + 1];
                    byte r = color[p + 2];
                    byte a = hasAlpha ? color[p + 3] : (byte)255;
                    if (!hasAlpha && mask is not null)
                    {
                        bool transparent = mask[p] != 0 || mask[p + 1] != 0 || mask[p + 2] != 0;
                        a = transparent ? (byte)0 : (byte)255;
                    }
                    rgba[i] = r;
                    rgba[i + 1] = g;
                    rgba[i + 2] = b;
                    rgba[i + 3] = a;
                }
                return new ShellIconPixels(width, height, rgba);
            }

            // Monochrome icon: hbmMask holds the AND mask on top and the XOR mask below it.
            if (iconInfo.hbmMask != IntPtr.Zero && GetObject(iconInfo.hbmMask, Marshal.SizeOf<BITMAP>(), out BITMAP maskBitmap) != 0)
            {
                int width = maskBitmap.bmWidth;
                int totalHeight = maskBitmap.bmHeight;
                if (width <= 0 || totalHeight <= 0 || width > 256 || totalHeight > 512 || (totalHeight & 1) != 0) return null;
                int height = totalHeight / 2;
                byte[]? mask = GetDib32(iconInfo.hbmMask, width, totalHeight);
                if (mask is null) return null;
                byte[] rgba = new byte[width * height * 4];
                int stride = width * 4;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int top = y * stride + x * 4;
                        int bottom = (y + height) * stride + x * 4;
                        bool andBit = mask[top] != 0 || mask[top + 1] != 0 || mask[top + 2] != 0;
                        bool xorBit = mask[bottom] != 0 || mask[bottom + 1] != 0 || mask[bottom + 2] != 0;
                        int o = (y * width + x) * 4;
                        if (andBit && !xorBit)
                        {
                            rgba[o] = 0; rgba[o + 1] = 0; rgba[o + 2] = 0; rgba[o + 3] = 0;
                        }
                        else
                        {
                            byte value = xorBit ? (byte)255 : (byte)0;
                            if (andBit && xorBit) { rgba[o] = 0; rgba[o + 1] = 0; rgba[o + 2] = 0; rgba[o + 3] = 0; }
                            else { rgba[o] = value; rgba[o + 1] = value; rgba[o + 2] = value; rgba[o + 3] = 255; }
                        }
                    }
                }
                return new ShellIconPixels(width, height, rgba);
            }
            return null;
        }
        finally
        {
            if (iconInfo.hbmMask != IntPtr.Zero) { try { DeleteObject(iconInfo.hbmMask); } catch { } }
            if (iconInfo.hbmColor != IntPtr.Zero) { try { DeleteObject(iconInfo.hbmColor); } catch { } }
        }
    }

    static byte[]? GetDib32(IntPtr hBitmap, int width, int height)
    {
        if (hBitmap == IntPtr.Zero || width <= 0 || height <= 0 || width > 256 || height > 512) return null;
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BI_RGB,
        };
        byte[] pixels = new byte[width * height * 4];
        IntPtr hdc = GetDC(IntPtr.Zero);
        try
        {
            if (hdc == IntPtr.Zero) return null;
            int lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref header, 0);
            return lines == height ? pixels : null;
        }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
        }
    }
}

/// <summary>UI helper that renders a Shell icon image when enabled/available and otherwise falls back to a glyph.</summary>
public static class ShellIconUi
{
    /// <summary>
    /// Non-blocking lookup for rows/sidebar/Home: returns a cached Shell icon immediately, schedules a background
    /// resolve on a cache miss and returns null so the caller renders its built-in glyph until the icon is ready.
    /// Never calls SHGetFileInfoW on the UI thread.
    /// </summary>
    public static ImageSource? TryForEntry(AwafStore store, FileEntry entry, bool large = false)
    {
        if (!store.UseShellIcons.Value || entry is null) return null;
        var request = ShellIconService.BuildStoreEntryRequest(store, entry, large);
        return TryRequest(store, request);
    }

    public static ImageSource? TryForPath(AwafStore store, string? path, bool large = false)
    {
        if (!store.UseShellIcons.Value || string.IsNullOrWhiteSpace(path)) return null;
        var request = ShellIconService.BuildPathRequest(path, large);
        return request is { } resolved ? TryRequest(store, resolved) : null;
    }

    static ImageSource? TryRequest(AwafStore store, ShellIconRequest request)
    {
        switch (ShellIconService.Lookup(request, out var info))
        {
            case ShellIconLookup.Cached:
                return info.Source;
            case ShellIconLookup.Failed:
            case ShellIconLookup.Suppressed:
                return null;
            default:
                store.RequestShellIcon(request);
                return null;
        }
    }

    public static Node ForEntry(AwafStore store, FileEntry entry, double size, SvgDocument fallback, string glyphClass = "", bool large = false, string? alt = null)
    {
        var source = TryForEntry(store, entry, large);
        if (source is not null)
            return new Image { Source = source, Width = (float)size, Height = (float)size, Alt = alt ?? entry.Name, Class = (ClassValue)"shell-icon" };
        return Ui.Glyph(fallback, FormatPx(size), glyphClass);
    }

    public static Node ForPath(AwafStore store, string? path, double size, SvgDocument fallback, string glyphClass = "", bool large = false, string? alt = null)
    {
        var source = TryForPath(store, path, large);
        if (source is not null)
        {
            string name = alt ?? "";
            if (name.Length == 0 && !string.IsNullOrWhiteSpace(path))
            {
                try { name = Path.GetFileName(path.TrimEnd('\\', '/')); } catch { name = path!; }
                if (name.Length == 0) name = path!;
            }
            return new Image { Source = source, Width = (float)size, Height = (float)size, Alt = name, Class = (ClassValue)"shell-icon" };
        }
        return Ui.Glyph(fallback, FormatPx(size), glyphClass);
    }

    static string FormatPx(double size) => size.ToString("0.##", CultureInfo.InvariantCulture) + "px";
}
