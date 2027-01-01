using Awaf.Core;
using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.UI;

namespace Awaf.App;

public sealed record BackdropImageInfo(
    string Path,
    long Length,
    DateTime LastWriteTimeUtc,
    int PixelWidth,
    int PixelHeight,
    ImageSource Source,
    Bitmap? Bitmap = null);

/// <summary>
/// Validates and decodes the single workspace backdrop image. File reads are bounded (16 MB) and image
/// dimensions are checked before decoding. The decoded <see cref="ImageSource"/> is cached against
/// path + byte length + last-write time so root rebuilds never re-read the file; changing, clearing or
/// disposing the owner releases the cached reference.
/// </summary>
public sealed class BackdropImageService : IDisposable
{
    public const long MaxFileBytes = 16L * 1024 * 1024;
    public const int MaxPixelDimension = 16384;
    public const int MaxPixelCount = 16_000_000;

    public static readonly string[] SupportedExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    sealed class CacheEntry(BackdropImageInfo info)
    {
        public BackdropImageInfo Info { get; } = info;
    }

    readonly object _gate = new();
    CacheEntry? _entry;
    int _readCount;
    int _decodeCount;
    bool _disposed;

    public int ReadCount { get { lock (_gate) return _readCount; } }
    public int DecodeCount { get { lock (_gate) return _decodeCount; } }
    public bool HasCached { get { lock (_gate) return _entry is not null; } }
    public ImageSource? CurrentSource { get { lock (_gate) return _entry?.Info.Source; } }
    public BackdropImageInfo? Current { get { lock (_gate) return _entry?.Info; } }

    public static bool IsSupportedExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        if (ext.Length == 0) return false;
        foreach (string supported in SupportedExtensions)
            if (string.Equals(ext, supported, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Validates the path, file type/size and decodes (or reuses the matching cached) image.</summary>
    public bool TryLoad(string? rawPath, out BackdropImageInfo? info, out string error)
    {
        info = null;
        error = "";
        string text = (rawPath ?? "").Trim().Trim('"').Trim();
        if (text.Length == 0)
        {
            error = Awaf.Core.Loc.T("请输入背景图文件路径。");
            return false;
        }
        if (text.IndexOf('\0') >= 0)
        {
            error = Awaf.Core.Loc.T("背景图路径格式无效。");
            return false;
        }
        if (!PathUtil.TryNormalize(text, null, out string fullPath, out string pathError))
        {
            error = string.IsNullOrWhiteSpace(pathError) ? Awaf.Core.Loc.T("背景图路径格式无效。") : pathError;
            return false;
        }
        if (!IsSupportedExtension(fullPath))
        {
            error = Awaf.Core.Loc.T("不支持的背景图格式，请选择 PNG、JPG、JPEG、WebP 或 BMP 图片。");
            return false;
        }

        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(fullPath);
        }
        catch (FileNotFoundException)
        {
            error = Awaf.Core.Loc.T("背景图文件不存在。");
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            error = Awaf.Core.Loc.T("背景图文件不存在。");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException or ArgumentException)
        {
            error = Awaf.Core.Loc.T("无法访问背景图文件，请检查路径与访问权限。");
            return false;
        }

        if ((attributes & FileAttributes.Directory) != 0 || Directory.Exists(fullPath))
        {
            error = Awaf.Core.Loc.T("请选择图片文件，而不是文件夹。");
            return false;
        }
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            error = Awaf.Core.Loc.T("不支持符号链接或重解析点文件，请选择本机普通图片文件。");
            return false;
        }
        if ((attributes & FileAttributes.Device) != 0)
        {
            error = Awaf.Core.Loc.T("请选择普通图片文件。");
            return false;
        }

        long length;
        DateTime lastWriteUtc;
        try
        {
            var fileInfo = new FileInfo(fullPath);
            if (!fileInfo.Exists)
            {
                error = Awaf.Core.Loc.T("背景图文件不存在。");
                return false;
            }
            length = fileInfo.Length;
            lastWriteUtc = fileInfo.LastWriteTimeUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException or ArgumentException)
        {
            error = Awaf.Core.Loc.T("无法读取背景图文件信息，请检查访问权限。");
            return false;
        }

        if (length <= 0)
        {
            error = Awaf.Core.Loc.T("背景图文件为空。");
            return false;
        }
        if (length > MaxFileBytes)
        {
            error = Awaf.Core.Loc.T($"背景图文件过大（{Formatting.Size(length)}），最大支持 16 MB。");
            return false;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                error = Awaf.Core.Loc.T("背景图服务已释放。");
                return false;
            }
            if (_entry is { } cached &&
                string.Equals(cached.Info.Path, fullPath, StringComparison.OrdinalIgnoreCase) &&
                cached.Info.Length == length &&
                cached.Info.LastWriteTimeUtc == lastWriteUtc)
            {
                info = cached.Info;
                return true;
            }
        }

        byte[] bytes;
        try
        {
            bytes = ReadBounded(fullPath);
        }
        catch (BackdropReadException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException or ArgumentException)
        {
            error = Awaf.Core.Loc.T("无法读取背景图文件，请检查访问权限。");
            return false;
        }

        if (length <= 0 || bytes.Length == 0)
        {
            error = Awaf.Core.Loc.T("背景图文件为空。");
            return false;
        }
        if (bytes.Length > MaxFileBytes)
        {
            error = Awaf.Core.Loc.T("背景图文件过大，最大支持 16 MB。");
            return false;
        }

        if (!ImageDimensions.TryRead(bytes, out int width, out int height) || width <= 0 || height <= 0)
        {
            error = Awaf.Core.Loc.T("无法识别图片格式或文件已损坏。");
            return false;
        }
        if (width > MaxPixelDimension || height > MaxPixelDimension || (long)width * height > MaxPixelCount)
        {
            error = Awaf.Core.Loc.T($"图片尺寸过大（{width} × {height}），超出安全解码上限。");
            return false;
        }

        Bitmap? bitmap = null;
        try
        {
            if (PngCodec.CanDecode(bytes)) bitmap = PngCodec.Decode(bytes);
            else if (JpegCodec.CanDecode(bytes)) bitmap = JpegCodec.Decode(bytes);
            else if (WebPCodec.CanDecode(bytes)) bitmap = WebPCodec.Decode(bytes);
            else if (BmpCodec.CanDecode(bytes)) bitmap = BmpCodec.Decode(bytes);
            if (bitmap is null)
            {
                error = Awaf.Core.Loc.T("无法识别图片格式或文件已损坏。");
                return false;
            }
            width = bitmap.Width;
            height = bitmap.Height;
        }
        catch (Exception)
        {
            try { bitmap?.Dispose(); } catch { }
            error = Awaf.Core.Loc.T("图片解码失败，文件可能已损坏。");
            return false;
        }
        if (width <= 0 || height <= 0 || width > MaxPixelDimension || height > MaxPixelDimension || (long)width * height > MaxPixelCount)
        {
            try { bitmap.Dispose(); } catch { }
            error = Awaf.Core.Loc.T($"图片尺寸过大（{width} × {height}），超出安全解码上限。");
            return false;
        }

        ImageSource source;
        try
        {
            source = ImageSource.FromBitmap(bitmap);
        }
        catch (Exception)
        {
            try { bitmap.Dispose(); } catch { }
            error = Awaf.Core.Loc.T("图片解码失败，文件可能已损坏。");
            return false;
        }

        var loaded = new BackdropImageInfo(fullPath, length, lastWriteUtc, width, height, source, bitmap);
        lock (_gate)
        {
            if (_disposed)
            {
                ReleaseEntry(loaded);
                error = Awaf.Core.Loc.T("背景图服务已释放。");
                return false;
            }
            _readCount++;
            _decodeCount++;
            var previous = _entry;
            _entry = new CacheEntry(loaded);
            if (!ReferenceEquals(previous?.Info.Source, source)) ReleaseEntry(previous?.Info);
        }
        info = loaded;
        return true;
    }

    static byte[] ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.SequentialScan);
        long streamLength = stream.Length;
        if (streamLength <= 0) throw new BackdropReadException(Awaf.Core.Loc.T("背景图文件为空。"));
        if (streamLength > MaxFileBytes) throw new BackdropReadException(Awaf.Core.Loc.T($"背景图文件过大（{Formatting.Size(streamLength)}），最大支持 16 MB。"));
        byte[] buffer = new byte[(int)streamLength];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0) break;
            total += read;
        }
        if (total == 0) throw new BackdropReadException(Awaf.Core.Loc.T("背景图文件为空。"));
        if (total > MaxFileBytes) throw new BackdropReadException(Awaf.Core.Loc.T("背景图文件过大，最大支持 16 MB。"));
        if (total != buffer.Length) Array.Resize(ref buffer, total);
        return buffer;
    }

    sealed class BackdropReadException(string message) : Exception(message);

    public void Clear()
    {
        CacheEntry? previous;
        lock (_gate)
        {
            previous = _entry;
            _entry = null;
        }
        ReleaseEntry(previous?.Info);
    }

    public void Dispose()
    {
        CacheEntry? previous;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            previous = _entry;
            _entry = null;
        }
        ReleaseEntry(previous?.Info);
    }

    static void ReleaseEntry(BackdropImageInfo? info)
    {
        if (info is null) return;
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
