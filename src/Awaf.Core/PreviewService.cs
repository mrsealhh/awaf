using System.Buffers.Binary;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;

namespace Awaf.Core;

public enum PreviewKind { None, Folder, Image, Text, Archive, Unsupported, Error, Media, Document }

public sealed record ArchivePreviewEntry(string Name, long UncompressedSize, long CompressedSize, bool IsDirectory);

public sealed record PreviewData(
    string Path,
    string Name,
    PreviewKind Kind,
    FileKind FileKind,
    long Size,
    DateTime Modified,
    DateTime Created,
    string? Text = null,
    byte[]? ImageBytes = null,
    int PixelWidth = 0,
    int PixelHeight = 0,
    int LineCount = 0,
    bool Truncated = false,
    int ChildCount = 0,
    string Message = "",
    string? LinkTarget = null,
    IReadOnlyList<ArchivePreviewEntry>? ArchiveEntries = null,
    int ArchiveEntryCount = 0,
    long ArchiveTotalBytes = 0,
    long ArchiveCompressedBytes = 0,
    bool ArchiveTruncated = false,
    MediaMetadata? Media = null,
    DocumentSummary? Document = null);

/// <summary>Reads bounded, safe previews without blocking the UI thread.</summary>
public static class PreviewService
{
    public const int MaxTextBytes = 96 * 1024;
    public const long MaxImageBytes = 32L * 1024 * 1024;

    public static PreviewData Load(string path, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string full;
        try { full = PathUtil.NormalizeOrThrow(path); }
        catch (Exception ex) { return Error(path, ex.Message); }

        if (Directory.Exists(full))
        {
            int count = 0;
            try
            {
                foreach (var _ in new DirectoryInfo(full).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
                {
                    ct.ThrowIfCancellationRequested();
                    count++;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
            var di = new DirectoryInfo(full);
            return new PreviewData(full, di.Name, PreviewKind.Folder, FileKind.Folder, 0, SafeModified(di), SafeCreated(di),
                ChildCount: count, LinkTarget: SafeLink(di), Message: count == 0 ? Awaf.Core.Loc.T("空文件夹") : Awaf.Core.Loc.T("可直接打开，或按 Space 快速查看"));
        }

        var fi = new FileInfo(full);
        if (!fi.Exists) return Error(full, Awaf.Core.Loc.T("文件不存在或已被移动。"));

        string ext = fi.Extension.ToLowerInvariant();
        var kind = FileClassifier.Classify(fi.Name, false);
        long size = SafeLength(fi);
        string? link = SafeLink(fi);

        if (IsInlineImage(ext))
        {
            if (size == 0) return FilePreview(fi, kind, PreviewKind.Error, Awaf.Core.Loc.T("图片文件为空。"));
            if (size > MaxImageBytes)
                return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T($"图片大于 {Formatting.Size(MaxImageBytes)}，未内嵌预览。双击用默认应用打开。"));
            try
            {
                byte[] bytes = File.ReadAllBytes(full);
                ImageDimensions.TryRead(bytes, out int width, out int height);
                return new PreviewData(full, fi.Name, PreviewKind.Image, kind, size, SafeModified(fi), SafeCreated(fi),
                    ImageBytes: bytes, PixelWidth: width, PixelHeight: height, LinkTarget: link);
            }
            catch (Exception ex) { return Error(full, Awaf.Core.Loc.T("无法读取图片：") + ex.Message); }
        }

        if (ext == ".zip")
            return LoadZipPreview(fi, full, link, ct);
        bool isTarGz = fi.Name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);
        if (ext == ".tar" || ext == ".tgz" || isTarGz)
            return LoadTarPreview(fi, full, isTarGz || ext == ".tgz", link, ct);

        if (kind is FileKind.Video or FileKind.Audio || IsMediaExtension(ext))
            return LoadMediaPreview(fi, full, kind, size, link, ct);

        if (DocumentMetadata.IsSupportedDocument(fi.Name))
            return LoadDocumentPreview(fi, full, kind, link, ct);

        if (kind is FileKind.Archive or FileKind.Executable or FileKind.Font or FileKind.Database or FileKind.Ebook)
            return FilePreview(fi, kind, PreviewKind.Unsupported, kind == FileKind.Archive
                ? Awaf.Core.Loc.T("当前仅支持 ZIP、TAR、TAR.GZ 压缩包摘要预览；其他压缩格式请双击用默认应用打开。")
                : Awaf.Core.Loc.T("此格式暂不支持内嵌预览。双击用默认应用打开。"));

        bool textKnown = FileClassifier.IsTextLike(fi.Name) || ext is ".md" or ".markdown" or ".mdx" or ".svg";
        if (!textKnown && kind != FileKind.Other)
            return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("此格式暂不支持内嵌预览。双击用默认应用打开。"));

        try
        {
            int toRead = (int)Math.Min(Math.Max(0, size), MaxTextBytes);
            byte[] buffer = new byte[toRead];
            int read = 0;
            using (var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                while (read < toRead)
                {
                    int n = stream.Read(buffer, read, toRead - read);
                    if (n <= 0) break;
                    read += n;
                }
            }
            ct.ThrowIfCancellationRequested();
            if (read < buffer.Length) Array.Resize(ref buffer, read);
            if (buffer.Length == 0)
                return new PreviewData(full, fi.Name, PreviewKind.Text, kind, size, SafeModified(fi), SafeCreated(fi), Text: "", LineCount: 0, LinkTarget: link);

            if (!textKnown && LooksBinary(buffer))
                return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("二进制文件无法以文本方式预览。"));

            string text = DecodeText(buffer, out bool binary);
            if (binary && !textKnown)
                return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("二进制文件无法以文本方式预览。"));

            bool truncated = size > read;
            int lines = CountLines(text);
            string message = truncated ? Awaf.Core.Loc.T($"仅显示开头 {Formatting.Size(read)} 内容") : "";
            return new PreviewData(full, fi.Name, PreviewKind.Text, kind, size, SafeModified(fi), SafeCreated(fi),
                Text: text, LineCount: lines, Truncated: truncated, Message: message, LinkTarget: link);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error(full, Awaf.Core.Loc.T("无法读取文件：") + ex.Message);
        }
    }

    static bool IsInlineImage(string ext) => ext is ".png" or ".jpg" or ".jpeg" or ".jfif" or ".gif" or ".webp" or ".bmp" or ".ico";

    static bool IsMediaExtension(string ext) => ext is
        ".mp3" or ".wav" or ".flac" or ".m4a" or ".aac" or ".ogg" or ".oga" or ".opus" or
        ".mp4" or ".m4v" or ".mov" or ".mkv" or ".webm";

    static PreviewData LoadMediaPreview(FileInfo fi, string full, FileKind kind, long size, string? link, CancellationToken ct)
    {
        if (size == 0)
            return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("音频或视频文件为空，无法解析元数据。双击用默认应用打开。"));
        MediaMetadata? media = null;
        try
        {
            media = MediaMetadata.TryRead(full, size, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch { media = null; }
        if (media is null)
            return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("无法解析此音频或视频的元数据，或容器格式暂不支持内嵌预览。双击用默认应用打开。"));
        return new PreviewData(full, fi.Name, PreviewKind.Media, kind, size, SafeModified(fi), SafeCreated(fi),
            Message: "", LinkTarget: link, Media: media);
    }

    static PreviewData LoadDocumentPreview(FileInfo fi, string full, FileKind kind, string? link, CancellationToken ct)
    {
        DocumentSummary? summary = DocumentMetadata.TryRead(full, ct);
        if (summary is null)
            return FilePreview(fi, kind, PreviewKind.Unsupported, Awaf.Core.Loc.T("此文档格式暂不支持内嵌预览。双击用默认应用打开。"));
        bool textSummary = summary.Format == DocumentFormat.Docx && summary.Succeeded && !string.IsNullOrEmpty(summary.Text);
        return new PreviewData(full, fi.Name, PreviewKind.Document, kind, SafeLength(fi), SafeModified(fi), SafeCreated(fi),
            Text: textSummary ? summary.Text : null,
            Message: summary.Message,
            LinkTarget: link,
            Document: summary);
    }

    const int MaxArchiveEntriesListed = 24;
    const long MaxArchivePreviewBytes = 1024L * 1024 * 1024;

    static PreviewData LoadZipPreview(FileInfo fi, string full, string? link, CancellationToken ct)
    {
        long zipSize = SafeLength(fi);
        if (zipSize == 0) return FilePreview(fi, FileKind.Archive, PreviewKind.Error, Awaf.Core.Loc.T("压缩包为空。"));
        if (zipSize > MaxArchivePreviewBytes)
            return FilePreview(fi, FileKind.Archive, PreviewKind.Unsupported, Awaf.Core.Loc.T("压缩包大于 1 GB，未生成条目预览。双击用默认应用打开。"));
        try
        {
            using var archive = ZipFile.OpenRead(full);
            int total = archive.Entries.Count;
            long totalBytes = 0, compressedBytes = 0;
            var listed = new List<ArchivePreviewEntry>(Math.Min(total, MaxArchiveEntriesListed));
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                bool isDir = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
                long uncompressed = 0, compressed = 0;
                try { uncompressed = entry.Length; compressed = entry.CompressedLength; } catch { }
                if (!isDir) { totalBytes += uncompressed; compressedBytes += compressed; }
                if (listed.Count < MaxArchiveEntriesListed)
                    listed.Add(new ArchivePreviewEntry(entry.FullName, uncompressed, compressed, isDir));
            }
            return new PreviewData(full, fi.Name, PreviewKind.Archive, FileKind.Archive, zipSize, SafeModified(fi), SafeCreated(fi),
                Message: total == 0 ? Awaf.Core.Loc.T("空压缩包") : Awaf.Core.Loc.T($"{total} 个条目 · 解压后 {Formatting.Size(totalBytes)}"), LinkTarget: link,
                ArchiveEntries: listed, ArchiveEntryCount: total, ArchiveTotalBytes: totalBytes,
                ArchiveCompressedBytes: compressedBytes, ArchiveTruncated: total > listed.Count);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException ex)
        {
            return FilePreview(fi, FileKind.Archive, PreviewKind.Error, Awaf.Core.Loc.T("无法读取 ZIP 压缩包：") + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error(full, Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message);
        }
    }

    static PreviewData LoadTarPreview(FileInfo fi, string full, bool gzip, string? link, CancellationToken ct)
    {
        long archiveSize = SafeLength(fi);
        if (archiveSize == 0) return FilePreview(fi, FileKind.Archive, PreviewKind.Error, Awaf.Core.Loc.T("压缩包为空。"));
        if (archiveSize > MaxArchivePreviewBytes)
            return FilePreview(fi, FileKind.Archive, PreviewKind.Unsupported, Awaf.Core.Loc.T("压缩包大于 1 GB，未生成条目预览。双击用默认应用打开。"));
        try
        {
            using var file = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using Stream stream = gzip ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false) : file;
            using var reader = new TarReader(stream, leaveOpen: false);
            int total = 0;
            long totalBytes = 0;
            var listed = new List<ArchivePreviewEntry>(MaxArchiveEntriesListed);
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                ct.ThrowIfCancellationRequested();
                if (total > 200000)
                    return FilePreview(fi, FileKind.Archive, PreviewKind.Unsupported, Awaf.Core.Loc.T("压缩包条目超过 200000 个，未生成条目预览。双击用默认应用打开。"));
                TarEntryType type = entry.EntryType;
                if (type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue;
                total++;
                bool isDir = type == TarEntryType.Directory;
                long uncompressed = 0;
                if (!isDir)
                {
                    try { uncompressed = Math.Max(0, entry.Length); } catch { }
                    totalBytes += uncompressed;
                }
                if (listed.Count < MaxArchiveEntriesListed)
                    listed.Add(new ArchivePreviewEntry(entry.Name ?? "", uncompressed, 0, isDir));
            }
            long compressedBytes = gzip ? archiveSize : totalBytes;
            return new PreviewData(full, fi.Name, PreviewKind.Archive, FileKind.Archive, archiveSize, SafeModified(fi), SafeCreated(fi),
                Message: total == 0 ? Awaf.Core.Loc.T("空压缩包") : Awaf.Core.Loc.T($"{total} 个条目 · 解压后 {Formatting.Size(totalBytes)}"), LinkTarget: link,
                ArchiveEntries: listed, ArchiveEntryCount: total, ArchiveTotalBytes: totalBytes,
                ArchiveCompressedBytes: compressedBytes, ArchiveTruncated: total > listed.Count);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException ex)
        {
            return FilePreview(fi, FileKind.Archive, PreviewKind.Error, Awaf.Core.Loc.T("无法读取 TAR 压缩包：") + ex.Message);
        }
        catch (EndOfStreamException)
        {
            return FilePreview(fi, FileKind.Archive, PreviewKind.Error, Awaf.Core.Loc.T("无法读取 TAR 压缩包：文件已损坏或内容不完整。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Error(full, Awaf.Core.Loc.T("无法读取压缩包：") + ex.Message);
        }
    }

    static bool LooksBinary(byte[] bytes)
    {
        if (bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF))) return false;
        int sample = Math.Min(bytes.Length, 8192);
        int control = 0;
        for (int i = 0; i < sample; i++)
        {
            byte b = bytes[i];
            if (b == 0) return true;
            if (b < 8 || (b > 13 && b < 32)) control++;
        }
        return control > sample / 12;
    }

    static string DecodeText(byte[] bytes, out bool binary)
    {
        binary = false;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        var strict = new UTF8Encoding(false, false);
        string text = strict.GetString(bytes);
        int replacement = 0;
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\uFFFD') replacement++;
        if (text.Length > 0 && replacement > Math.Max(3, text.Length / 50))
        {
            // Legacy single-byte text: fall back to Latin-1 so the preview is at least readable.
            binary = false;
            return Encoding.Latin1.GetString(bytes);
        }
        return text.Replace("\r\n", "\n").Replace('\r', '\n');
    }

    static int CountLines(string text)
    {
        if (text.Length == 0) return 0;
        int lines = 1;
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') lines++;
        return lines;
    }

    static PreviewData FilePreview(FileInfo fi, FileKind kind, PreviewKind previewKind, string message) =>
        new(fi.FullName, fi.Name, previewKind, kind, SafeLength(fi), SafeModified(fi), SafeCreated(fi), Message: message, LinkTarget: SafeLink(fi));

    static PreviewData Error(string path, string message) =>
        new(path, string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path), PreviewKind.Error, FileKind.Other, 0, DateTime.MinValue, DateTime.MinValue, Message: message);

    static long SafeLength(FileInfo fi) { try { return fi.Length; } catch { return 0; } }
    static DateTime SafeModified(FileSystemInfo info) { try { return info.LastWriteTime; } catch { return DateTime.MinValue; } }
    static DateTime SafeCreated(FileSystemInfo info) { try { return info.CreationTime; } catch { return DateTime.MinValue; } }
    static string? SafeLink(FileSystemInfo info) { try { return info.LinkTarget; } catch { return null; } }
}

public static class ImageDimensions
{
    public static bool TryRead(byte[] data, out int width, out int height)
    {
        width = height = 0;
        if (data.Length < 10) return false;
        try
        {
            // PNG
            if (data.Length >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(16, 4));
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(20, 4));
                return width > 0 && height > 0;
            }
            // GIF
            if (data[0] == 'G' && data[1] == 'I' && data[2] == 'F')
            {
                width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6, 2));
                height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8, 2));
                return width > 0 && height > 0;
            }
            // BMP
            if (data[0] == 'B' && data[1] == 'M' && data.Length >= 26)
            {
                width = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(18, 4)));
                height = Math.Abs(BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(22, 4)));
                return width > 0 && height > 0;
            }
            // JPEG: scan for SOFn markers.
            if (data[0] == 0xFF && data[1] == 0xD8)
            {
                int i = 2;
                while (i + 8 < data.Length)
                {
                    if (data[i] != 0xFF) { i++; continue; }
                    byte marker = data[i + 1];
                    if (marker is 0xD8 or 0x01 or 0xD0 or 0xD1 or 0xD2 or 0xD3 or 0xD4 or 0xD5 or 0xD6 or 0xD7) { i += 2; continue; }
                    if (i + 3 >= data.Length) break;
                    int length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i + 2, 2));
                    if (length < 2) break;
                    if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        height = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i + 5, 2));
                        width = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i + 7, 2));
                        return width > 0 && height > 0;
                    }
                    i += 2 + length;
                }
            }
            // WebP (VP8X canvas size; VP8 lossy; VP8L lossless)
            if (data.Length >= 30 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P')
            {
                string chunk = Encoding.ASCII.GetString(data, 12, 4);
                if (chunk == "VP8X")
                {
                    width = 1 + (data[24] | data[25] << 8 | data[26] << 16);
                    height = 1 + (data[27] | data[28] << 8 | data[29] << 16);
                    return true;
                }
                if (chunk == "VP8 " && data.Length >= 30)
                {
                    width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(26, 2)) & 0x3FFF;
                    height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(28, 2)) & 0x3FFF;
                    return width > 0 && height > 0;
                }
                if (chunk == "VP8L" && data.Length >= 25)
                {
                    uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(21, 4));
                    width = (int)(bits & 0x3FFF) + 1;
                    height = (int)((bits >> 14) & 0x3FFF) + 1;
                    return true;
                }
            }
        }
        catch
        {
            // Malformed image headers simply yield unknown dimensions.
        }
        return false;
    }
}
