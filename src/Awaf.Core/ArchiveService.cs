using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace Awaf.Core;

public enum ArchiveConflictPolicy
{
    Rename,
    Overwrite,
    Skip,
}

public enum ArchiveFormat
{
    Zip,
    Tar,
    TarGz,
    GZip,
    SevenZip,
    Rar,
}

public sealed record ArchiveExtractOptions(
    ArchiveConflictPolicy Conflicts = ArchiveConflictPolicy.Rename,
    int MaxEntries = 20000,
    long MaxTotalBytes = 4L * 1024 * 1024 * 1024);

public sealed record ArchiveExtractResult(
    bool Succeeded,
    string DestinationDirectory,
    int FilesExtracted,
    int DirectoriesCreated,
    long BytesExtracted,
    int Skipped,
    string Message,
    IReadOnlyList<string> Errors);

public sealed record ArchiveCreateOptions(
    CompressionLevel CompressionLevel = CompressionLevel.Optimal,
    int MaxEntries = 200000);

public sealed record ArchiveCreateResult(
    bool Succeeded,
    string ZipPath,
    int FilesAdded,
    int DirectoriesAdded,
    long BytesWritten,
    int Skipped,
    string Message,
    IReadOnlyList<string> Errors)
{
    /// <summary>Archive format written by the creation call (ZIP for legacy results).</summary>
    public ArchiveFormat Format { get; init; } = ArchiveFormat.Zip;
}

public sealed record ArchiveEntryInfo(
    string Name,
    bool IsDirectory,
    long Size,
    long CompressedSize,
    bool Unsafe,
    bool Special);

public sealed record ArchiveListResult(
    bool Succeeded,
    string Path,
    ArchiveFormat? Format,
    string Message,
    IReadOnlyList<ArchiveEntryInfo> Entries,
    int TotalEntries,
    int FileCount,
    int DirectoryCount,
    long TotalUncompressedBytes,
    long TotalCompressedBytes,
    bool Truncated,
    string? Error);

/// <summary>
/// Safe archive extraction (ZIP, TAR, TAR.GZ/TGZ and single-file GZ) and ZIP creation without
/// external dependencies (NativeAOT compatible).
/// - Entries that would escape the destination (Zip Slip: rooted paths, drive prefixes, ".." segments)
///   or carry invalid names are skipped and reported in <see cref="ArchiveExtractResult.Errors"/>.
/// - Symlinks, hard links and device/FIFO entries in TAR archives are never followed or created; they are skipped.
/// - Entry count and total expanded size are validated before any file is written; the actual number of
///   decompressed bytes is also enforced while copying.
/// - Every file is written to a ".part" temp file in the destination directory and moved into place only
///   after a complete copy, so failed or cancelled entries never leave partial files behind.
/// - Completed files are preserved on failures and cancellation; temporary files are always cleaned up,
///   and a destination folder created by this call is removed again when nothing was extracted.
/// - ZIP creation streams each file into a temp ".part" archive next to the destination and only moves it
///   into place after the archive was completely written; cancellation or failure deletes the temp archive.
/// </summary>
public static partial class ArchiveService
{
    const int BufferSize = 80 * 1024;
    const long ProgressIntervalMs = 80;

    static readonly EnumerationOptions s_createEnumeration = new()
    {
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
    };

    sealed record PlannedEntry(ZipArchiveEntry Entry, string RawName, string FullPath, string DisplayName, bool IsDirectory, long Length, bool Unsafe);

    sealed record TarPlannedEntry(string RawName, string FullPath, string DisplayName, bool IsDirectory, long Length, bool Unsafe, bool Special);

    sealed record ZipPlanItem(string SourcePath, string EntryName, bool IsDirectory, long Size);

    sealed class ArchiveLimitExceededException(string message) : Exception(message);

    // ---- Format detection -----------------------------------------------------------------------------

    /// <summary>Returns true when the name, extension or (for existing files) content looks like a supported archive.</summary>
    public static bool IsSupportedArchive(string? archivePath) => DetectFormat(archivePath) is not null;

    /// <summary>
    /// Detects the archive format by compound extension first (.zip, .tar, .tar.gz, .tgz, .gz),
    /// falling back to file content sniffing (magic bytes) for other or missing extensions.
    /// </summary>
    public static ArchiveFormat? DetectFormat(string? archivePath)
    {
        if (string.IsNullOrWhiteSpace(archivePath)) return null;
        string path = archivePath.Trim().Trim('"');
        if (path.Length == 0) return null;
        ArchiveFormat? byExtension = DetectFormatByExtension(path);
        if (byExtension is not null) return byExtension;
        try
        {
            if (File.Exists(path)) return SniffFormat(path);
        }
        catch
        {
            // Unreadable paths are reported by the extraction entry point; detection simply fails here.
        }
        return null;
    }

    static ArchiveFormat? DetectFormatByExtension(string path)
    {
        string name = path;
        try { name = Path.GetFileName(path); } catch { /* keep raw text */ }
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.TarGz;
        if (name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.TarGz;
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.Tar;
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.Zip;
        if (name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) return ArchiveFormat.GZip;
        return null;
    }

    static ArchiveFormat? SniffFormat(string path)
    {
        byte[] header = new byte[512];
        int read;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        }
        if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B &&
            (header[2] == 0x03 || header[2] == 0x05 || header[2] == 0x07) &&
            (header[3] == 0x04 || header[3] == 0x06 || header[3] == 0x08))
            return ArchiveFormat.Zip;

        if (read >= 2 && header[0] == 0x1F && header[1] == 0x8B)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                byte[] inner = new byte[512];
                int innerRead = gzip.ReadAtLeast(inner, inner.Length, throwOnEndOfStream: false);
                if (LooksLikeTarHeader(inner, innerRead)) return ArchiveFormat.TarGz;
            }
            catch
            {
                // A corrupt gzip stream is still reported as GZIP so extraction can give a format-aware error.
            }
            return ArchiveFormat.GZip;
        }

        if (LooksLikeTarHeader(header, read)) return ArchiveFormat.Tar;
        return null;
    }

    static bool LooksLikeTarHeader(byte[] buffer, int length)
    {
        if (length < 262) return false;
        return buffer[257] == (byte)'u' && buffer[258] == (byte)'s' && buffer[259] == (byte)'t' &&
               buffer[260] == (byte)'a' && buffer[261] == (byte)'r';
    }

    /// <summary>
    /// Extracts any supported archive, detecting the format by extension or content and dispatching
    /// to the ZIP, TAR, TAR.GZ/TGZ or single-file GZ path.
    /// </summary>
    #pragma warning disable CA1068 // Optional gate trails the token to preserve the existing source-compatible parameter order.
    public static Task<ArchiveExtractResult> ExtractAsync(
        string archivePath,
        string destinationDirectory,
        ArchiveExtractOptions? options = null,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
    {
        options ??= new ArchiveExtractOptions();
        return Task.Run(() => ExtractAutoCore(archivePath, destinationDirectory, options, progress, ct, gate), ct);
    }

    static ArchiveExtractResult ExtractAutoCore(
        string archivePath,
        string destinationDirectory,
        ArchiveExtractOptions options,
        IProgress<FileOperationProgress>? progress,
        CancellationToken ct,
        OperationPauseGate? gate)
    {
        string dest = destinationDirectory ?? "";
        if (options.MaxEntries < 1 || options.MaxTotalBytes < 1)
            return Failure(dest, Awaf.Core.Loc.T("解压限制设置无效：条目数和总大小上限必须大于 0。"));

        if (string.IsNullOrWhiteSpace(archivePath))
            return Failure(dest, Awaf.Core.Loc.T("未指定要解压的压缩包。"));

        string archiveFull;
        try
        {
            archiveFull = PathUtil.NormalizeOrThrow(archivePath);
        }
        catch (Exception ex)
        {
            return Failure(dest, Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message);
        }
        if (!File.Exists(archiveFull))
            return Failure(dest, Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archiveFull)}”。"));

        try
        {
            dest = PathUtil.NormalizeOrThrow(destinationDirectory ?? "");
        }
        catch (Exception ex)
        {
            return Failure(dest, Awaf.Core.Loc.T("解压目标文件夹路径无效：") + ex.Message);
        }
        if (File.Exists(dest))
            return Failure(dest, Awaf.Core.Loc.T($"目标位置“{Path.GetFileName(dest)}”是同名文件，无法作为解压文件夹。"));

        ArchiveFormat? format = DetectFormatByExtension(archiveFull);
        try
        {
            format ??= SniffFormat(archiveFull);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Failure(dest, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }
        if (format is null)
            return Failure(dest, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。"));

        ct.ThrowIfCancellationRequested();

        return format.Value switch
        {
            ArchiveFormat.Zip => ExtractCore(archiveFull, dest, options, progress, gate, ct),
            ArchiveFormat.Tar => ExtractTarCore(archiveFull, dest, ArchiveFormat.Tar, options, progress, ct, gate),
            ArchiveFormat.TarGz => ExtractTarCore(archiveFull, dest, ArchiveFormat.TarGz, options, progress, ct, gate),
            ArchiveFormat.GZip => ExtractGZipCore(archiveFull, dest, options, progress, ct, gate),
            _ => Failure(dest, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。")),
        };
    }

    /// <summary>
    /// Lists archive entries without extracting anything. Supports ZIP, TAR, TAR.GZ/TGZ and single-file GZ.
    /// The scan is bounded by <paramref name="maxEntries"/> and a maximum archive file size; at most
    /// <paramref name="limit"/> entries are returned while counts and sizes cover the whole archive.
    /// </summary>
    public static Task<ArchiveListResult> ListAsync(
        string archivePath,
        int limit = 100,
        int maxEntries = 20000,
        CancellationToken ct = default)
        => Task.Run(() => List(archivePath, limit, maxEntries, ct), ct);

    const int DefaultListLimit = 100;
    const int DefaultMaxListEntries = 20000;
    const long MaxListArchiveBytes = 1024L * 1024 * 1024;

    static ArchiveListResult ListFailure(string path, string message, ArchiveFormat? format = null) =>
        new(false, path, format, message, [], 0, 0, 0, 0, 0, false, message);

    static long SaturatingAdd(long a, long b)
    {
        if (b <= 0) return a;
        return a > long.MaxValue - b ? long.MaxValue : a + b;
    }

    static bool IsSafeListEntryName(string raw)
    {
        string probeRoot = Path.Combine(Path.GetTempPath(), "awaf-archive-listing-root");
        return TryResolveEntryPath(raw, probeRoot, out _, out _);
    }

    public static ArchiveListResult List(
        string archivePath,
        int limit = DefaultListLimit,
        int maxEntries = DefaultMaxListEntries,
        CancellationToken ct = default)
    {
        string rawPath = archivePath ?? "";
        if (limit < 1) return ListFailure(rawPath, Awaf.Core.Loc.T("列出条目上限必须大于 0。"));
        if (maxEntries < 1) return ListFailure(rawPath, Awaf.Core.Loc.T("压缩包条目扫描上限必须大于 0。"));
        if (string.IsNullOrWhiteSpace(archivePath))
            return ListFailure(rawPath, Awaf.Core.Loc.T("未指定要查看的压缩包。"));

        string archiveFull;
        try
        {
            archiveFull = PathUtil.NormalizeOrThrow(archivePath);
        }
        catch (Exception ex)
        {
            return ListFailure(rawPath, Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message);
        }
        if (Directory.Exists(archiveFull))
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"路径“{Path.GetFileName(archiveFull)}”是文件夹，不是压缩包。"));
        if (!File.Exists(archiveFull))
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archiveFull)}”。"));

        long archiveLength;
        try { archiveLength = new FileInfo(archiveFull).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }
        if (archiveLength > MaxListArchiveBytes)
            return ListFailure(archiveFull, Awaf.Core.Loc.T($"压缩包文件过大（{Formatting.Size(archiveLength)}），超过列出上限（{Formatting.Size(MaxListArchiveBytes)}）。"));

        ArchiveFormat? format = DetectFormatByExtension(archiveFull);
        try
        {
            format ??= SniffFormat(archiveFull);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }
        if (format is null)
            return ListFailure(archiveFull, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。"));

        ct.ThrowIfCancellationRequested();
        return format.Value switch
        {
            ArchiveFormat.Zip => ListZipCore(archiveFull, archiveLength, limit, maxEntries, ct),
            ArchiveFormat.Tar => ListTarCore(archiveFull, archiveLength, ArchiveFormat.Tar, limit, maxEntries, ct),
            ArchiveFormat.TarGz => ListTarCore(archiveFull, archiveLength, ArchiveFormat.TarGz, limit, maxEntries, ct),
            ArchiveFormat.GZip => ListGZipCore(archiveFull, archiveLength, limit, ct),
            _ => ListFailure(archiveFull, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。")),
        };
    }

    static ArchiveListResult ListZipCore(string archiveFull, long archiveLength, int limit, int maxEntries, CancellationToken ct)
    {
        try
        {
            using var stream = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            var zipEntries = archive.Entries;
            if (zipEntries.Count > maxEntries)
                return ListFailure(archiveFull, Awaf.Core.Loc.T($"压缩包包含 {zipEntries.Count} 个条目，超过列出上限 {maxEntries}。"), ArchiveFormat.Zip);

            var entries = new List<ArchiveEntryInfo>(Math.Min(limit, zipEntries.Count));
            int total = 0, files = 0, dirs = 0;
            long uncompressed = 0, compressed = 0;
            bool truncated = false;
            foreach (var entry in zipEntries)
            {
                ct.ThrowIfCancellationRequested();
                string raw = entry.FullName ?? "";
                bool isDir = raw.EndsWith('/') || raw.EndsWith('\\');
                long size = 0, packed = 0;
                if (!isDir)
                {
                    size = entry.Length;
                    if (size < 0) size = 0;
                    packed = entry.CompressedLength;
                    if (packed < 0) packed = 0;
                }
                bool safe = IsSafeListEntryName(raw);
                total++;
                if (isDir) dirs++; else files++;
                uncompressed = SaturatingAdd(uncompressed, size);
                compressed = SaturatingAdd(compressed, packed);
                if (entries.Count < limit)
                    entries.Add(new ArchiveEntryInfo(raw, isDir, size, packed, Unsafe: !safe, Special: false));
                else
                    truncated = true;
            }
            if (compressed == 0) compressed = archiveLength;
            string message = Awaf.Core.Loc.T($"共 {total} 个条目（{files} 个文件，{dirs} 个文件夹）。");
            return new ArchiveListResult(true, archiveFull, ArchiveFormat.Zip, message, entries, total, files, dirs,
                uncompressed, compressed, truncated, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取 ZIP 压缩包：文件已损坏或不是有效的 ZIP 压缩包。"), ArchiveFormat.Zip);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex), ArchiveFormat.Zip);
        }
    }

    static ArchiveListResult ListTarCore(string archiveFull, long archiveLength, ArchiveFormat format, int limit, int maxEntries, CancellationToken ct)
    {
        string label = format == ArchiveFormat.TarGz ? "TAR.GZ" : "TAR";
        string corruptMessage = Awaf.Core.Loc.T($"无法读取 {label} 压缩包：文件已损坏或不是有效的 {label} 归档。");
        try
        {
            using var file = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Stream rawStream = format == ArchiveFormat.TarGz
                ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false)
                : file;
            CrcReadStream? crcStream = format == ArchiveFormat.TarGz ? new CrcReadStream(rawStream) : null;
            using var reader = new TarReader(crcStream ?? rawStream, leaveOpen: false);
            var entries = new List<ArchiveEntryInfo>(Math.Min(limit, 64));
            int total = 0, files = 0, dirs = 0;
            long uncompressed = 0;
            bool truncated = false;
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                ct.ThrowIfCancellationRequested();
                TarEntryType type = entry.EntryType;
                if (type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes)
                    continue;
                string raw = entry.Name ?? "";
                if (type is TarEntryType.Directory && IsTarRootMarker(raw))
                {
                    DrainEntry(entry, ct);
                    continue;
                }

                total++;
                if (total > maxEntries)
                    return ListFailure(archiveFull, Awaf.Core.Loc.T($"压缩包包含的条目超过列出上限 {maxEntries}。"), format);

                bool isDir = type is TarEntryType.Directory;
                bool isRegular = type is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;
                bool special = !isDir && !isRegular;
                long size = 0;
                if (isRegular)
                {
                    size = entry.Length;
                    if (size < 0) size = 0;
                }
                bool safe = IsSafeListEntryName(raw);
                if (isDir) dirs++;
                else if (isRegular) files++;
                uncompressed = SaturatingAdd(uncompressed, size);
                if (entries.Count < limit)
                    entries.Add(new ArchiveEntryInfo(raw, isDir, size, 0, Unsafe: !safe, Special: special));
                else
                    truncated = true;

                long drained = DrainEntry(entry, ct);
                if (isRegular && drained != size)
                    return ListFailure(archiveFull, corruptMessage, format);
            }

            if (crcStream is not null)
            {
                byte[] drainBuffer = new byte[BufferSize];
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (crcStream.Read(drainBuffer, 0, drainBuffer.Length) <= 0) break;
                }
                if (!TryVerifyGZipIntegrity(archiveFull, crcStream.Crc, crcStream.BytesRead))
                    return ListFailure(archiveFull, corruptMessage, format);
            }

            string message = Awaf.Core.Loc.T($"共 {total} 个条目（{files} 个文件，{dirs} 个文件夹）。");
            return new ArchiveListResult(true, archiveFull, format, message, entries, total, files, dirs,
                uncompressed, archiveLength, truncated, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or FormatException)
        {
            return ListFailure(archiveFull, corruptMessage, format);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex), format);
        }
    }

    static ArchiveListResult ListGZipCore(string archiveFull, long archiveLength, int limit, CancellationToken ct)
    {
        try
        {
            using (var probe = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                Span<byte> magic = stackalloc byte[2];
                if (probe.ReadAtLeast(magic, 2, throwOnEndOfStream: false) < 2 || magic[0] != 0x1F || magic[1] != 0x8B)
                    return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"), ArchiveFormat.GZip);
            }
            if (!TryReadGZipTrailer(archiveFull, out _, out uint uncompressedSize))
                return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"), ArchiveFormat.GZip);

            ct.ThrowIfCancellationRequested();
            string fileName = Path.GetFileName(archiveFull);
            string entryName = GetArchiveBaseName(archiveFull);
            if (entryName.Length == 0) entryName = fileName;
            long size = uncompressedSize;
            var entries = new List<ArchiveEntryInfo>(1);
            bool truncated = limit < 1;
            if (!truncated) entries.Add(new ArchiveEntryInfo(entryName, IsDirectory: false, size, archiveLength, Unsafe: false, Special: false));
            string message = Awaf.Core.Loc.T("共 1 个条目（1 个文件，0 个文件夹）。");
            return new ArchiveListResult(true, archiveFull, ArchiveFormat.GZip, message, entries, 1, 1, 0,
                size, archiveLength, truncated, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return ListFailure(archiveFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex), ArchiveFormat.GZip);
        }
    }

    #pragma warning disable CA1068 // Optional gate trails the token to preserve the existing source-compatible parameter order.
    public static Task<ArchiveExtractResult> ExtractZipAsync(
        string zipPath,
        string destinationDirectory,
        ArchiveExtractOptions? options = null,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
    {
        options ??= new ArchiveExtractOptions();
        return Task.Run(() => ExtractCore(zipPath, destinationDirectory, options, progress, gate, ct), ct);
    }
#pragma warning restore CA1068

    static void Checkpoint(OperationPauseGate? gate, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (gate is not null) gate.WaitIfPaused(ct);
    }

    /// <summary>Strips a supported compound extension (.tar.gz, .tgz, .tar, .zip, .gz) or the last extension.</summary>
    public static string GetArchiveBaseName(string? archivePath)
    {
        string name;
        try { name = Path.GetFileName((archivePath ?? "").Trim().Trim('"')); }
        catch { name = (archivePath ?? "").Trim().Trim('"'); }
        name = (name ?? "").Trim();
        if (name.Length == 0) return "";
        if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) && name.Length > 7) return name[..^7];
        if (name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) && name.Length > 4) return name[..^4];
        if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) && name.Length > 4) return name[..^4];
        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && name.Length > 4) return name[..^4];
        if (name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && name.Length > 3) return name[..^3];
        try { return Path.GetFileNameWithoutExtension(name); }
        catch { return name; }
    }

    /// <summary>
    /// Returns a non-existing extraction folder next to the archive (or inside <paramref name="parentDirectory"/>).
    /// Compound extensions such as ".tar.gz" are stripped as a whole ("backup.tar.gz" -> "backup").
    /// Existing names are disambiguated as "name (2)", "name (3)", ...
    /// </summary>
    public static string SuggestExtractDirectory(string zipPath, string? parentDirectory = null)
    {
        string zipFull = (zipPath ?? "").Trim().Trim('"');
        try { if (zipFull.Length > 0) zipFull = PathUtil.NormalizeOrThrow(zipFull); }
        catch { /* fall back to the raw text for the archive name */ }

        string parent;
        if (!string.IsNullOrWhiteSpace(parentDirectory))
        {
            parent = PathUtil.NormalizeOrThrow(parentDirectory);
        }
        else
        {
            try { parent = Path.GetDirectoryName(zipFull) ?? ""; }
            catch { parent = ""; }
            if (parent.Length == 0) parent = Directory.GetCurrentDirectory();
        }

        string baseName = GetArchiveBaseName(zipFull).Trim();
        if (baseName.Length == 0 || !FileNameValidator.TryValidateFolderName(baseName, out _))
            baseName = Awaf.Core.Loc.T("解压文件");

        string candidate = Path.Combine(parent, baseName);
        if (!PathUtil.Exists(candidate)) return candidate;
        return PathUtil.GetUniqueDestination(parent, baseName, isDirectory: true, copyStyle: false);
    }

    /// <summary>
    /// Returns a non-existing zip path in <paramref name="parentDirectory"/>:
    /// "name.zip", "name (2).zip", "name (3).zip", ...
    /// </summary>
    public static string SuggestArchivePath(string parentDir, string baseName) =>
        SuggestArchivePath(parentDir, baseName, ArchiveFormat.Zip);

    /// <summary>
    /// Returns a non-existing archive path in <paramref name="parentDirectory"/> using the extension
    /// of <paramref name="format"/>: ".zip", ".tar" or ".tar.gz" with "name (2)" disambiguation.
    /// </summary>
    public static string SuggestArchivePath(string parentDir, string baseName, ArchiveFormat format)
    {
        string extension = format switch
        {
            ArchiveFormat.Zip => ".zip",
            ArchiveFormat.Tar => ".tar",
            ArchiveFormat.TarGz => ".tar.gz",
            _ => ".zip",
        };

        string parent;
        try { parent = PathUtil.NormalizeOrThrow(parentDir); }
        catch { parent = (parentDir ?? "").Trim().Trim('"'); }
        if (parent.Length == 0) parent = Directory.GetCurrentDirectory();

        string name = (baseName ?? "").Trim();
        if (format == ArchiveFormat.TarGz)
        {
            if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) && name.Length > 7) name = name[..^7].Trim();
            else if (name.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) && name.Length > 4) name = name[..^4].Trim();
        }
        else if (format == ArchiveFormat.Tar)
        {
            if (name.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) && name.Length > 4) name = name[..^4].Trim();
        }
        else
        {
            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && name.Length > 4) name = name[..^4].Trim();
        }
        if (name.Length == 0) name = "Archive";
        string desired = name + extension;
        if (!FileNameValidator.TryValidate(desired, out _))
        {
            name = "Archive";
            desired = "Archive" + extension;
        }
        string candidate = Path.Combine(parent, desired);
        if (!PathUtil.Exists(candidate)) return candidate;
        if (format == ArchiveFormat.Zip)
            return PathUtil.GetUniqueDestination(parent, desired, isDirectory: false, copyStyle: false);
        for (int n = 2; n < 100000; n++)
        {
            candidate = Path.Combine(parent, $"{name} ({n}){extension}");
            if (!PathUtil.Exists(candidate)) return candidate;
        }
        return Path.Combine(parent, $"{name} - {Guid.NewGuid():N}{extension}");
    }

    // ---- ZIP extraction -------------------------------------------------------------------------------

    static ArchiveExtractResult ExtractCore(
        string zipPath,
        string destinationDirectory,
        ArchiveExtractOptions options,
        IProgress<FileOperationProgress>? progress,
        OperationPauseGate? gate,
        CancellationToken ct)
    {
        string dest = destinationDirectory ?? "";
        if (options.MaxEntries < 1 || options.MaxTotalBytes < 1)
            return Failure(dest, Awaf.Core.Loc.T("解压限制设置无效：条目数和总大小上限必须大于 0。"));

        if (string.IsNullOrWhiteSpace(zipPath))
            return Failure(dest, Awaf.Core.Loc.T("未指定要解压的压缩包。"));

        string zipFull;
        try
        {
            zipFull = PathUtil.NormalizeOrThrow(zipPath);
        }
        catch (Exception ex)
        {
            return Failure(dest, Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message);
        }
        if (!File.Exists(zipFull))
            return Failure(dest, Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(zipFull)}”。"));

        try
        {
            dest = PathUtil.NormalizeOrThrow(destinationDirectory ?? "");
        }
        catch (Exception ex)
        {
            return Failure(dest, Awaf.Core.Loc.T("解压目标文件夹路径无效：") + ex.Message);
        }
        if (File.Exists(dest))
            return Failure(dest, Awaf.Core.Loc.T($"目标位置“{Path.GetFileName(dest)}”是同名文件，无法作为解压文件夹。"));

        Checkpoint(gate, ct);

        try
        {
            using var stream = new FileStream(zipFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            return ExtractOpened(archive, dest, options, progress, gate, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException)
        {
            return Failure(dest, Awaf.Core.Loc.T("无法读取 ZIP 压缩包：文件已损坏或不是有效的 ZIP 压缩包。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Failure(dest, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }
    }

    static ArchiveExtractResult ExtractOpened(
        ZipArchive archive,
        string dest,
        ArchiveExtractOptions options,
        IProgress<FileOperationProgress>? progress,
        OperationPauseGate? gate,
        CancellationToken ct)
    {
        var planned = new List<PlannedEntry>();
        var errors = new List<string>();
        int skipped = 0;
        long totalBytes = 0;
        int totalFiles = 0;

        var entries = archive.Entries;
        if (entries.Count == 0)
            return Failure(dest, Awaf.Core.Loc.T("压缩包为空，没有可解压的内容。"));
        if (entries.Count > options.MaxEntries)
            return Failure(dest, Awaf.Core.Loc.T($"压缩包包含 {entries.Count} 个条目，超过上限 {options.MaxEntries}，已停止解压。"));

        long totalDeclared = 0;
        foreach (var entry in entries)
        {
            Checkpoint(gate, ct);
            string raw = entry.FullName ?? "";
            bool isDir = raw.EndsWith('/') || raw.EndsWith('\\');
            long length = 0;
            if (!isDir)
            {
                length = entry.Length;
                if (length < 0) length = 0;
                if (length > options.MaxTotalBytes)
                    return Failure(dest, Awaf.Core.Loc.T($"条目“{raw}”解压后大小（{Formatting.Size(length)}）超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                if (totalDeclared > options.MaxTotalBytes - length)
                    return Failure(dest, Awaf.Core.Loc.T($"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                totalDeclared += length;
            }

            if (!TryResolveEntryPath(raw, dest, out string fullPath, out string pathError))
            {
                errors.Add(pathError);
                skipped++;
                planned.Add(new PlannedEntry(entry, raw, "", raw, isDir, length, Unsafe: true));
                continue;
            }

            string displayName = Path.GetFileName(fullPath);
            if (displayName.Length == 0) displayName = raw;
            planned.Add(new PlannedEntry(entry, raw, fullPath, displayName, isDir, length, Unsafe: false));
            if (!isDir)
            {
                totalFiles++;
                totalBytes += length;
            }
        }

        Checkpoint(gate, ct);

        if (!planned.Any(p => !p.Unsafe))
        {
            string onlyError = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("压缩包中没有可解压的内容。");
            return new ArchiveExtractResult(false, dest, 0, 0, 0, skipped,
                errors.Count > 1 ? Awaf.Core.Loc.T($"没有可安全解压的条目，已跳过 {skipped} 项：{onlyError}") : onlyError,
                errors.Count > 0 ? errors.ToArray() : [onlyError]);
        }

        bool destExisted = Directory.Exists(dest);
        if (!destExisted)
        {
            try
            {
                Directory.CreateDirectory(dest);
            }
            catch (Exception ex)
            {
                return Failure(dest, Awaf.Core.Loc.T("无法创建解压目标文件夹：") + FriendlyError(ex));
            }
        }

        int filesExtracted = 0;
        int dirsCreated = 0;
        long bytesExtracted = 0;
        int completed = 0;
        long bytesDone = 0;
        bool fatal = false;

        var clock = Stopwatch.StartNew();
        long lastReportMs = -1000;

        void Report(string name, int completedCount, long doneBytes, bool force)
        {
            if (progress is null) return;
            long now = clock.ElapsedMilliseconds;
            if (!force && now - lastReportMs < ProgressIntervalMs) return;
            lastReportMs = now;
            progress.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), name, completedCount, totalFiles, doneBytes, totalBytes));
        }

        try
        {
            foreach (var item in planned)
            {
                if (item.Unsafe) continue;
                Checkpoint(gate, ct);

                if (item.IsDirectory)
                {
                    try
                    {
                        if (File.Exists(item.FullPath))
                        {
                            errors.Add(Awaf.Core.Loc.T($"无法创建文件夹“{item.DisplayName}”：已存在同名文件。"));
                            continue;
                        }
                        if (!Directory.Exists(item.FullPath))
                        {
                            Directory.CreateDirectory(item.FullPath);
                            dirsCreated++;
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        errors.Add(Awaf.Core.Loc.T($"无法创建文件夹“{item.DisplayName}”：{FriendlyError(ex)}"));
                    }
                    continue;
                }

                string target = item.FullPath;
                bool skipEntry = false;
                if (options.Conflicts == ArchiveConflictPolicy.Rename)
                {
                    if (PathUtil.Exists(target))
                    {
                        string parent = Path.GetDirectoryName(target) ?? dest;
                        target = PathUtil.GetUniqueDestination(parent, Path.GetFileName(target), isDirectory: false, copyStyle: false);
                    }
                }
                else if (options.Conflicts == ArchiveConflictPolicy.Skip)
                {
                    if (PathUtil.Exists(target)) skipEntry = true;
                }
                else // Overwrite
                {
                    if (Directory.Exists(target))
                    {
                        errors.Add(Awaf.Core.Loc.T($"无法覆盖同名文件夹“{item.DisplayName}”。"));
                        skipped++;
                        completed++;
                        bytesDone += item.Length;
                        Report(item.DisplayName, completed, bytesDone, true);
                        continue;
                    }
                }

                if (skipEntry)
                {
                    skipped++;
                    completed++;
                    bytesDone += item.Length;
                    Report(item.DisplayName, completed, bytesDone, true);
                    continue;
                }

                string? tempPath = null;
                long entryBytes = 0;
                try
                {
                    string? parentDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                        dirsCreated++;
                    }
                    if (string.IsNullOrEmpty(parentDir)) parentDir = dest;

                    tempPath = Path.Combine(parentDir, ".awaf-extract-" + Guid.NewGuid().ToString("N") + ".part");
                    using (var input = item.Entry.Open())
                    using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
                    {
                        byte[] buffer = new byte[BufferSize];
                        while (true)
                        {
                            Checkpoint(gate, ct);
                            int read = input.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            // Check again after reading: pausing must stop writes until resumed.
                            Checkpoint(gate, ct);
                            entryBytes += read;
                            if (entryBytes > options.MaxTotalBytes || bytesExtracted > options.MaxTotalBytes - entryBytes)
                                throw new ArchiveLimitExceededException(Awaf.Core.Loc.T($"压缩包实际解压大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                            output.Write(buffer, 0, read);
                            Report(item.DisplayName, completed, bytesDone + entryBytes, false);
                        }
                    }

                    Checkpoint(gate, ct);
                    try { File.SetLastWriteTime(tempPath, item.Entry.LastWriteTime.LocalDateTime); } catch { }

                    if (options.Conflicts == ArchiveConflictPolicy.Overwrite && File.Exists(target))
                    {
                        try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
                    }
                    File.Move(tempPath, target, overwrite: options.Conflicts == ArchiveConflictPolicy.Overwrite);
                    tempPath = null;
                    filesExtracted++;
                    bytesExtracted += entryBytes;
                    bytesDone += entryBytes;
                    completed++;
                    Report(item.DisplayName, completed, bytesDone, true);
                }
                catch (OperationCanceledException) { throw; }
                catch (ArchiveLimitExceededException ex)
                {
                    errors.Add(ex.Message);
                    fatal = true;
                    break;
                }
                catch (InvalidDataException)
                {
                    errors.Add(Awaf.Core.Loc.T("无法读取 ZIP 压缩包：文件数据已损坏或格式无效。"));
                    fatal = true;
                    break;
                }
                catch (Exception ex)
                {
                    errors.Add(Awaf.Core.Loc.T($"解压“{item.DisplayName}”失败：{FriendlyError(ex)}"));
                    completed++;
                    bytesDone += Math.Min(entryBytes, item.Length);
                    Report(item.DisplayName, completed, bytesDone, true);
                }
                finally
                {
                    if (tempPath is not null) TryDeleteFile(tempPath);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (!destExisted && filesExtracted == 0)
                TryDeleteDirectory(dest);
            throw;
        }

        if (totalFiles > 0)
            progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), "", completed, totalFiles, bytesDone, totalBytes));

        bool succeeded = !fatal && errors.Count == 0;
        if (!succeeded && !destExisted && filesExtracted == 0)
            TryDeleteDirectory(dest);

        string message;
        if (!succeeded)
        {
            string first = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("解压失败。");
            message = filesExtracted > 0
                ? Awaf.Core.Loc.T($"解压完成，但出现 {errors.Count} 个问题：{first}")
                : first;
        }
        else if (skipped > 0)
        {
            message = filesExtracted > 0 ? Awaf.Core.Loc.T($"已解压 {filesExtracted} 个文件，跳过 {skipped} 项。") : Awaf.Core.Loc.T($"没有解压文件，跳过 {skipped} 项。");
        }
        else
        {
            message = filesExtracted > 0 ? Awaf.Core.Loc.T($"已解压 {filesExtracted} 个文件。") : Awaf.Core.Loc.T("压缩包中没有可解压的文件。");
        }

        return new ArchiveExtractResult(succeeded, dest, filesExtracted, dirsCreated, bytesExtracted, skipped, message,
            errors.Count > 0 ? errors.ToArray() : []);
    }

    // ---- TAR / TAR.GZ extraction ----------------------------------------------------------------------

    static Stream OpenTarStream(FileStream file, ArchiveFormat format) =>
        format == ArchiveFormat.TarGz ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false) : file;

    static bool IsTarRootMarker(string raw)
    {
        if (raw.Length == 0 || raw.StartsWith('/')) return false;
        string name = raw.Replace('\\', '/').TrimEnd('/');
        return name == ".";
    }

    static long DrainEntry(TarEntry entry, CancellationToken ct)
    {
        Stream? data = entry.DataStream;
        if (data is null) return 0;
        byte[] buffer = new byte[BufferSize];
        long total = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int read = data.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }

    static ArchiveExtractResult ExtractTarCore(
        string archivePath,
        string dest,
        ArchiveFormat format,
        ArchiveExtractOptions options,
        IProgress<FileOperationProgress>? progress,
        CancellationToken ct,
        OperationPauseGate? gate = null)
    {
        string label = format == ArchiveFormat.TarGz ? "TAR.GZ" : "TAR";
        string corruptMessage = Awaf.Core.Loc.T($"无法读取 {label} 压缩包：文件已损坏或不是有效的 {label} 归档。");

        // Pass 1: validate every entry (count, declared sizes, path safety, special entries) before writing.
        var planned = new List<TarPlannedEntry>();
        var errors = new List<string>();
        int skipped = 0;
        long totalDeclared = 0;
        int totalFiles = 0;
        long totalBytes = 0;
        int entryCount = 0;

        try
        {
            using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Stream rawStream = format == ArchiveFormat.TarGz
                ? new GZipStream(file, CompressionMode.Decompress, leaveOpen: false)
                : file;
            CrcReadStream? crcStream = format == ArchiveFormat.TarGz ? new CrcReadStream(rawStream) : null;
            using var reader = new TarReader(crcStream ?? rawStream, leaveOpen: false);
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                Checkpoint(gate, ct);
                TarEntryType type = entry.EntryType;
                if (type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes)
                    continue;

                entryCount++;
                if (entryCount > options.MaxEntries)
                    return Failure(dest, Awaf.Core.Loc.T($"压缩包包含的条目超过上限 {options.MaxEntries}，已停止解压。"));

                string raw = entry.Name ?? "";
                if (type is TarEntryType.Directory)
                {
                    if (IsTarRootMarker(raw))
                    {
                        planned.Add(new TarPlannedEntry(raw, "", raw, IsDirectory: true, 0, Unsafe: false, Special: true));
                        DrainEntry(entry, ct);
                        continue;
                    }
                    if (!TryResolveEntryPath(raw, dest, out string dirPath, out string dirError))
                    {
                        errors.Add(dirError);
                        skipped++;
                        planned.Add(new TarPlannedEntry(raw, "", raw, IsDirectory: true, 0, Unsafe: true, Special: false));
                        DrainEntry(entry, ct);
                        continue;
                    }
                    string dirName = Path.GetFileName(dirPath);
                    if (dirName.Length == 0) dirName = raw;
                    planned.Add(new TarPlannedEntry(raw, dirPath, dirName, IsDirectory: true, 0, Unsafe: false, Special: false));
                    DrainEntry(entry, ct);
                    continue;
                }

                bool isRegular = type is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;
                if (!isRegular)
                {
                    errors.Add(Awaf.Core.Loc.T($"已跳过符号链接或特殊条目“{raw}”。"));
                    skipped++;
                    planned.Add(new TarPlannedEntry(raw, "", raw, IsDirectory: false, 0, Unsafe: false, Special: true));
                    DrainEntry(entry, ct);
                    continue;
                }

                long length = entry.Length;
                if (length < 0) length = 0;
                if (length > options.MaxTotalBytes)
                    return Failure(dest, Awaf.Core.Loc.T($"条目“{raw}”解压后大小（{Formatting.Size(length)}）超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                if (totalDeclared > options.MaxTotalBytes - length)
                    return Failure(dest, Awaf.Core.Loc.T($"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                totalDeclared += length;

                if (!TryResolveEntryPath(raw, dest, out string filePath, out string pathError))
                {
                    errors.Add(pathError);
                    skipped++;
                    planned.Add(new TarPlannedEntry(raw, "", raw, IsDirectory: false, length, Unsafe: true, Special: false));
                    long drainedUnsafe = DrainEntry(entry, ct);
                    if (drainedUnsafe != length) return Failure(dest, corruptMessage);
                    continue;
                }

                string displayName = Path.GetFileName(filePath);
                if (displayName.Length == 0) displayName = raw;
                totalFiles++;
                totalBytes += length;
                planned.Add(new TarPlannedEntry(raw, filePath, displayName, IsDirectory: false, length, Unsafe: false, Special: false));
                long drained = DrainEntry(entry, ct);
                if (drained != length) return Failure(dest, corruptMessage);
            }

            if (crcStream is not null)
            {
                byte[] drainBuffer = new byte[BufferSize];
                while (true)
                {
                    Checkpoint(gate, ct);
                    if (crcStream.Read(drainBuffer, 0, drainBuffer.Length) <= 0) break;
                }
                if (!TryVerifyGZipIntegrity(archivePath, crcStream.Crc, crcStream.BytesRead))
                    return Failure(dest, corruptMessage);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException) { return Failure(dest, corruptMessage); }
        catch (EndOfStreamException) { return Failure(dest, corruptMessage); }
        catch (FormatException) { return Failure(dest, corruptMessage); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Failure(dest, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }

        if (entryCount == 0)
            return Failure(dest, Awaf.Core.Loc.T("压缩包为空，没有可解压的内容。"));

        if (!planned.Any(p => !p.Unsafe && !p.Special))
        {
            string onlyError = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("压缩包中没有可解压的内容。");
            return new ArchiveExtractResult(false, dest, 0, 0, 0, skipped,
                errors.Count > 1 ? Awaf.Core.Loc.T($"没有可安全解压的条目，已跳过 {skipped} 项：{onlyError}") : onlyError,
                errors.Count > 0 ? errors.ToArray() : [onlyError]);
        }

        bool destExisted = Directory.Exists(dest);
        if (!destExisted)
        {
            try
            {
                Directory.CreateDirectory(dest);
            }
            catch (Exception ex)
            {
                return Failure(dest, Awaf.Core.Loc.T("无法创建解压目标文件夹：") + FriendlyError(ex));
            }
        }

        int filesExtracted = 0;
        int dirsCreated = 0;
        long bytesExtracted = 0;
        int completed = 0;
        long bytesDone = 0;
        bool fatal = false;

        var clock = Stopwatch.StartNew();
        long lastReportMs = -1000;

        void Report(string name, int completedCount, long doneBytes, bool force)
        {
            if (progress is null) return;
            long now = clock.ElapsedMilliseconds;
            if (!force && now - lastReportMs < ProgressIntervalMs) return;
            lastReportMs = now;
            progress.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), name, completedCount, totalFiles, doneBytes, totalBytes));
        }

        // Pass 2: stream the archive again and extract the validated plan.
        try
        {
            using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using Stream stream = OpenTarStream(file, format);
            using var reader = new TarReader(stream, leaveOpen: false);
            int index = 0;
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                Checkpoint(gate, ct);
                TarEntryType type = entry.EntryType;
                if (type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes)
                    continue;
                if (index >= planned.Count)
                {
                    errors.Add(Awaf.Core.Loc.T("压缩包内容在解压过程中发生变化，已停止解压。"));
                    fatal = true;
                    break;
                }
                var item = planned[index++];
                if (item.Unsafe || item.Special)
                {
                    DrainEntry(entry, ct);
                    continue;
                }

                if (item.IsDirectory)
                {
                    try
                    {
                        if (File.Exists(item.FullPath))
                        {
                            errors.Add(Awaf.Core.Loc.T($"无法创建文件夹“{item.DisplayName}”：已存在同名文件。"));
                            continue;
                        }
                        if (!Directory.Exists(item.FullPath))
                        {
                            Directory.CreateDirectory(item.FullPath);
                            dirsCreated++;
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        errors.Add(Awaf.Core.Loc.T($"无法创建文件夹“{item.DisplayName}”：{FriendlyError(ex)}"));
                    }
                    continue;
                }

                string target = item.FullPath;
                bool skipEntry = false;
                if (options.Conflicts == ArchiveConflictPolicy.Rename)
                {
                    if (PathUtil.Exists(target))
                    {
                        string parent = Path.GetDirectoryName(target) ?? dest;
                        target = PathUtil.GetUniqueDestination(parent, Path.GetFileName(target), isDirectory: false, copyStyle: false);
                    }
                }
                else if (options.Conflicts == ArchiveConflictPolicy.Skip)
                {
                    if (PathUtil.Exists(target)) skipEntry = true;
                }
                else // Overwrite
                {
                    if (Directory.Exists(target))
                    {
                        errors.Add(Awaf.Core.Loc.T($"无法覆盖同名文件夹“{item.DisplayName}”。"));
                        skipped++;
                        completed++;
                        bytesDone += item.Length;
                        Report(item.DisplayName, completed, bytesDone, true);
                        DrainEntry(entry, ct);
                        continue;
                    }
                }

                if (skipEntry)
                {
                    skipped++;
                    completed++;
                    bytesDone += item.Length;
                    Report(item.DisplayName, completed, bytesDone, true);
                    DrainEntry(entry, ct);
                    continue;
                }

                string? tempPath = null;
                long entryBytes = 0;
                try
                {
                    string? parentDir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                    {
                        Directory.CreateDirectory(parentDir);
                        dirsCreated++;
                    }
                    if (string.IsNullOrEmpty(parentDir)) parentDir = dest;

                    tempPath = Path.Combine(parentDir, ".awaf-extract-" + Guid.NewGuid().ToString("N") + ".part");
                    using (Stream? input = entry.DataStream)
                    using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
                    {
                        if (input is not null)
                        {
                            byte[] buffer = new byte[BufferSize];
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                Checkpoint(gate, ct);
                                entryBytes += read;
                                if (entryBytes > options.MaxTotalBytes || bytesExtracted > options.MaxTotalBytes - entryBytes)
                                    throw new ArchiveLimitExceededException(Awaf.Core.Loc.T($"压缩包实际解压大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                                output.Write(buffer, 0, read);
                                Report(item.DisplayName, completed, bytesDone + entryBytes, false);
                            }
                        }
                    }

                    Checkpoint(gate, ct);
                    if (entryBytes != item.Length)
                        throw new InvalidDataException("TAR entry length mismatch.");
                    try { File.SetLastWriteTime(tempPath, entry.ModificationTime.LocalDateTime); } catch { }

                    if (options.Conflicts == ArchiveConflictPolicy.Overwrite && File.Exists(target))
                    {
                        try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
                    }
                    File.Move(tempPath, target, overwrite: options.Conflicts == ArchiveConflictPolicy.Overwrite);
                    tempPath = null;
                    filesExtracted++;
                    bytesExtracted += entryBytes;
                    bytesDone += entryBytes;
                    completed++;
                    Report(item.DisplayName, completed, bytesDone, true);
                }
                catch (OperationCanceledException) { throw; }
                catch (ArchiveLimitExceededException ex)
                {
                    errors.Add(ex.Message);
                    fatal = true;
                    break;
                }
                catch (InvalidDataException)
                {
                    errors.Add(Awaf.Core.Loc.T($"无法读取 {label} 压缩包：文件数据已损坏或格式无效。"));
                    fatal = true;
                    break;
                }
                catch (Exception ex)
                {
                    errors.Add(Awaf.Core.Loc.T($"解压“{item.DisplayName}”失败：{FriendlyError(ex)}"));
                    completed++;
                    bytesDone += Math.Min(entryBytes, item.Length);
                    Report(item.DisplayName, completed, bytesDone, true);
                    try { DrainEntry(entry, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch { /* best effort to keep the reader aligned */ }
                }
                finally
                {
                    if (tempPath is not null) TryDeleteFile(tempPath);
                }
            }
            if (!fatal && index < planned.Count)
            {
                errors.Add(Awaf.Core.Loc.T("压缩包内容在解压过程中不完整或已发生变化，已停止解压。"));
                fatal = true;
            }
        }
        catch (OperationCanceledException)
        {
            if (!destExisted && filesExtracted == 0)
                TryDeleteDirectory(dest);
            throw;
        }
        catch (InvalidDataException)
        {
            errors.Add(corruptMessage);
            fatal = true;
        }
        catch (EndOfStreamException)
        {
            errors.Add(corruptMessage);
            fatal = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            errors.Add(Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
            fatal = true;
        }

        if (totalFiles > 0)
            progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), "", completed, totalFiles, bytesDone, totalBytes));

        bool succeeded = !fatal && errors.Count == 0;
        if (!succeeded && !destExisted && filesExtracted == 0)
            TryDeleteDirectory(dest);

        string message;
        if (!succeeded)
        {
            string first = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("解压失败。");
            message = filesExtracted > 0
                ? Awaf.Core.Loc.T($"解压完成，但出现 {errors.Count} 个问题：{first}")
                : first;
        }
        else if (skipped > 0)
        {
            message = filesExtracted > 0 ? Awaf.Core.Loc.T($"已解压 {filesExtracted} 个文件，跳过 {skipped} 项。") : Awaf.Core.Loc.T($"没有解压文件，跳过 {skipped} 项。");
        }
        else
        {
            message = filesExtracted > 0 ? Awaf.Core.Loc.T($"已解压 {filesExtracted} 个文件。") : Awaf.Core.Loc.T("压缩包中没有可解压的文件。");
        }

        return new ArchiveExtractResult(succeeded, dest, filesExtracted, dirsCreated, bytesExtracted, skipped, message,
            errors.Count > 0 ? errors.ToArray() : []);
    }

    // ---- Single-file GZ extraction --------------------------------------------------------------------

    static long TryReadGZipUncompressedSize(string path)
    {
        return TryReadGZipTrailer(path, out _, out uint size) ? size : 0;
    }

    static bool TryReadGZipTrailer(string path, out uint crc, out uint size)
    {
        crc = 0;
        size = 0;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < 18) return false;
            stream.Seek(-8, SeekOrigin.End);
            Span<byte> buffer = stackalloc byte[8];
            if (stream.Read(buffer) != 8) return false;
            crc = BinaryPrimitives.ReadUInt32LittleEndian(buffer[..4]);
            size = BinaryPrimitives.ReadUInt32LittleEndian(buffer[4..]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    static bool TryVerifyGZipIntegrity(string path, uint actualCrc, long actualBytes)
    {
        if (!TryReadGZipTrailer(path, out uint expectedCrc, out uint expectedSize)) return false;
        return actualCrc == expectedCrc && unchecked((uint)actualBytes) == expectedSize;
    }

    static readonly uint[] s_crc32Table = CreateCrc32Table();

    static uint[] CreateCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            table[i] = value;
        }
        return table;
    }

    static uint UpdateCrc32(uint crc, byte[] buffer, int offset, int count)
    {
        for (int i = 0; i < count; i++)
            crc = s_crc32Table[(crc ^ buffer[offset + i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
            crc = s_crc32Table[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    sealed class CrcReadStream(Stream inner) : Stream
    {
        uint _crc = 0xFFFFFFFF;

        public uint Crc => _crc ^ 0xFFFFFFFF;
        public long BytesRead { get; private set; }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            if (read > 0)
            {
                _crc = UpdateCrc32(_crc, buffer, offset, read);
                BytesRead += read;
            }
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            int read = inner.Read(buffer);
            if (read > 0)
            {
                _crc = UpdateCrc32(_crc, buffer[..read]);
                BytesRead += read;
            }
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    static string GetGZipOutputName(string archivePath)
    {
        string name = "";
        try { name = Path.GetFileName(archivePath); } catch { /* keep default */ }
        if (name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) && name.Length > 3)
            name = name[..^3];
        else
        {
            try { name = Path.GetFileNameWithoutExtension(name); } catch { /* keep raw */ }
        }
        name = name.Trim();
        while (name.EndsWith('.')) name = name[..^1].TrimEnd();
        if (name.Length == 0 || !FileNameValidator.TryValidate(name, out _))
            name = Awaf.Core.Loc.T("解压文件");
        return name;
    }

    static ArchiveExtractResult ExtractGZipCore(
        string archivePath,
        string dest,
        ArchiveExtractOptions options,
        IProgress<FileOperationProgress>? progress,
        CancellationToken ct,
        OperationPauseGate? gate = null)
    {
        string outputName = GetGZipOutputName(archivePath);
        long estimated = TryReadGZipUncompressedSize(archivePath);
        if (estimated > options.MaxTotalBytes)
            return Failure(dest, Awaf.Core.Loc.T($"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));

        bool destExisted = Directory.Exists(dest);
        if (!destExisted)
        {
            try
            {
                Directory.CreateDirectory(dest);
            }
            catch (Exception ex)
            {
                return Failure(dest, Awaf.Core.Loc.T("无法创建解压目标文件夹：") + FriendlyError(ex));
            }
        }

        string target = Path.Combine(dest, outputName);
        if (File.Exists(target) || Directory.Exists(target))
        {
            if (options.Conflicts == ArchiveConflictPolicy.Rename)
            {
                target = PathUtil.GetUniqueDestination(dest, outputName, isDirectory: false, copyStyle: false);
            }
            else if (options.Conflicts == ArchiveConflictPolicy.Skip)
            {
                return new ArchiveExtractResult(true, dest, 0, 0, 0, 1, Awaf.Core.Loc.T("没有解压文件，跳过 1 项。"), []);
            }
            else if (Directory.Exists(target))
            {
                if (!destExisted) TryDeleteEmptyDirectory(dest);
                return Failure(dest, Awaf.Core.Loc.T($"无法覆盖同名文件夹“{outputName}”。"));
            }
        }

        var clock = Stopwatch.StartNew();
        long lastReportMs = -1000;
        long entryBytes = 0;
        void Report(int completedCount, bool force)
        {
            if (progress is null) return;
            long now = clock.ElapsedMilliseconds;
            if (!force && now - lastReportMs < ProgressIntervalMs) return;
            lastReportMs = now;
            long total = Math.Max(estimated, entryBytes);
            progress.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), outputName, completedCount, 1, entryBytes, total));
        }

        string? tempPath = null;
        string? failMessage = null;
        bool fatal = false;
        bool canceled = false;
        try
        {
            tempPath = Path.Combine(dest, ".awaf-extract-" + Guid.NewGuid().ToString("N") + ".part");
            Checkpoint(gate, ct);
            using (var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var input = new GZipStream(file, CompressionMode.Decompress, leaveOpen: false))
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            {
                byte[] buffer = new byte[BufferSize];
                uint crc = 0xFFFFFFFF;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Checkpoint(gate, ct);
                    entryBytes += read;
                    if (entryBytes > options.MaxTotalBytes)
                        throw new ArchiveLimitExceededException(Awaf.Core.Loc.T($"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
                    crc = UpdateCrc32(crc, buffer, 0, read);
                    output.Write(buffer, 0, read);
                    Report(0, false);
                }
                if (!TryVerifyGZipIntegrity(archivePath, crc ^ 0xFFFFFFFF, entryBytes))
                    throw new InvalidDataException("GZIP integrity check failed.");
            }

            Checkpoint(gate, ct);
            try { File.SetLastWriteTime(tempPath, File.GetLastWriteTime(archivePath)); } catch { }
            if (options.Conflicts == ArchiveConflictPolicy.Overwrite && File.Exists(target))
            {
                try { File.SetAttributes(target, FileAttributes.Normal); } catch { }
            }
            File.Move(tempPath, target, overwrite: options.Conflicts == ArchiveConflictPolicy.Overwrite);
            tempPath = null;
        }
        catch (OperationCanceledException)
        {
            canceled = true;
            throw;
        }
        catch (ArchiveLimitExceededException ex)
        {
            failMessage = ex.Message;
            fatal = true;
        }
        catch (InvalidDataException)
        {
            failMessage = Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。");
            fatal = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            failMessage = Awaf.Core.Loc.T($"解压“{outputName}”失败：{FriendlyError(ex)}");
            fatal = true;
        }
        finally
        {
            if (tempPath is not null) TryDeleteFile(tempPath);
            if (canceled && !destExisted) TryDeleteEmptyDirectory(dest);
        }

        if (fatal)
        {
            if (!destExisted) TryDeleteEmptyDirectory(dest);
            return Failure(dest, failMessage ?? Awaf.Core.Loc.T("解压失败。"));
        }

        if (entryBytes > options.MaxTotalBytes)
        {
            if (!destExisted) TryDeleteEmptyDirectory(dest);
            return Failure(dest, Awaf.Core.Loc.T($"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。"));
        }

        progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("解压"), "", 1, 1, entryBytes, Math.Max(estimated, entryBytes)));
        return new ArchiveExtractResult(true, dest, 1, 0, entryBytes, 0, Awaf.Core.Loc.T("已解压 1 个文件。"), []);
    }

    // ---- ZIP creation ---------------------------------------------------------------------------------

    public static Task<ArchiveCreateResult> CreateZipAsync(
        IReadOnlyList<string> sourcePaths,
        string zipPath,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
        => CreateZipAsync(sourcePaths, zipPath, null, progress, ct);

    public static Task<ArchiveCreateResult> CreateZipAsync(
        IReadOnlyList<string> sourcePaths,
        string zipPath,
        ArchiveCreateOptions? options,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        options ??= new ArchiveCreateOptions();
        return Task.Run(() => CreateZipCore(sourcePaths, zipPath, options, progress, ct), ct);
    }

    static ArchiveCreateResult CreateFailure(string zipPath, string message) =>
        new(false, zipPath, 0, 0, 0, 0, message, [message]);

    static string SanitizeEntrySegment(string name) => (name ?? "").Replace('\\', '/').Replace('/', '_');

    static string MakeUniqueRootName(string desired, bool isDirectory, HashSet<string> used)
    {
        string candidate = desired;
        if (used.Add(candidate)) return candidate;
        string stem = isDirectory ? desired : Path.GetFileNameWithoutExtension(desired);
        string ext = isDirectory ? "" : Path.GetExtension(desired);
        for (int n = 2; n < 100000; n++)
        {
            candidate = $"{stem} ({n}){ext}";
            if (used.Add(candidate)) return candidate;
        }
        candidate = $"{stem} ({Guid.NewGuid():N}){ext}";
        used.Add(candidate);
        return candidate;
    }

    static void TrySetZipTimestamp(ZipArchiveEntry entry, DateTime lastWrite)
    {
        try
        {
            DateTime local = lastWrite.Kind == DateTimeKind.Utc ? lastWrite.ToLocalTime() : lastWrite;
            if (local.Year < 1980) local = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Local);
            else if (local.Year > 2107) local = new DateTime(2107, 12, 31, 23, 59, 58, DateTimeKind.Local);
            entry.LastWriteTime = new DateTimeOffset(local);
        }
        catch
        {
            // Timestamps outside the ZIP range or unavailable are left at the default value.
        }
    }

    static ArchiveCreateResult CreateZipCore(
        IReadOnlyList<string> sourcePaths,
        string zipPath,
        ArchiveCreateOptions options,
        IProgress<FileOperationProgress>? progress,
        CancellationToken ct)
    {
        string rawZip = zipPath ?? "";
        if (options.MaxEntries < 1)
            return CreateFailure(rawZip, Awaf.Core.Loc.T("压缩限制设置无效：条目数上限必须大于 0。"));
        if (sourcePaths is null || sourcePaths.Count == 0)
            return CreateFailure(rawZip, Awaf.Core.Loc.T("未选择要压缩的文件或文件夹。"));

        string zipFull;
        try
        {
            zipFull = PathUtil.NormalizeOrThrow(zipPath ?? "");
        }
        catch (Exception ex)
        {
            return CreateFailure(rawZip, Awaf.Core.Loc.T("压缩包保存路径无效：") + ex.Message);
        }
        if (Directory.Exists(zipFull))
            return CreateFailure(zipFull, Awaf.Core.Loc.T($"目标位置“{Path.GetFileName(zipFull)}”是文件夹，无法创建压缩包。"));

        string parent;
        try { parent = Path.GetDirectoryName(zipFull) ?? ""; }
        catch (Exception ex) { return CreateFailure(zipFull, Awaf.Core.Loc.T("无法确定压缩包保存位置：") + ex.Message); }
        if (parent.Length == 0)
            return CreateFailure(zipFull, Awaf.Core.Loc.T("无法确定压缩包保存位置。"));
        bool parentExisted = Directory.Exists(parent);
        if (!parentExisted)
        {
            try { Directory.CreateDirectory(parent); }
            catch (Exception ex)
            {
                return CreateFailure(zipFull, Awaf.Core.Loc.T("无法创建压缩包保存位置：") + FriendlyError(ex));
            }
        }

        ct.ThrowIfCancellationRequested();

        var plan = new List<ZipPlanItem>();
        var errors = new List<string>();
        var usedRootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        bool fatal = false;

        bool AddPlanItem(ZipPlanItem item)
        {
            if (plan.Count >= options.MaxEntries)
            {
                errors.Add(Awaf.Core.Loc.T($"压缩项目数量超过上限 {options.MaxEntries}，已停止压缩。"));
                fatal = true;
                return false;
            }
            plan.Add(item);
            return true;
        }

        bool AddDirectoryTree(DirectoryInfo directory, string entryPrefix)
        {
            ct.ThrowIfCancellationRequested();
            List<FileSystemInfo> children;
            try
            {
                children = directory.EnumerateFileSystemInfos("*", s_createEnumeration)
                    .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T($"无法读取文件夹“{directory.Name}”：{FriendlyError(ex)}"));
                skipped++;
                return true;
            }

            foreach (var child in children)
            {
                ct.ThrowIfCancellationRequested();
                if (fatal) return false;
                FileAttributes attributes;
                try { attributes = child.Attributes; }
                catch (Exception ex)
                {
                    errors.Add(Awaf.Core.Loc.T($"无法访问“{child.Name}”：{FriendlyError(ex)}"));
                    skipped++;
                    continue;
                }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // Symlinks/junctions are skipped to avoid traversing loops or archiving external targets.
                    skipped++;
                    continue;
                }
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    string childName = SanitizeEntrySegment(child.Name);
                    string entryName = entryPrefix + childName + "/";
                    if (!AddPlanItem(new ZipPlanItem(child.FullName, entryName, IsDirectory: true, 0))) return false;
                    if (!AddDirectoryTree((DirectoryInfo)child, entryName)) return false;
                }
                else
                {
                    string filePath;
                    try { filePath = Path.GetFullPath(child.FullName); }
                    catch { filePath = child.FullName; }
                    if (string.Equals(filePath, zipFull, StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }
                    long size = 0;
                    try { size = ((FileInfo)child).Length; } catch { }
                    string entryName = entryPrefix + SanitizeEntrySegment(child.Name);
                    if (!AddPlanItem(new ZipPlanItem(child.FullName, entryName, IsDirectory: false, size))) return false;
                }
            }
            return true;
        }

        foreach (string rawSource in sourcePaths)
        {
            ct.ThrowIfCancellationRequested();
            if (fatal) break;
            if (string.IsNullOrWhiteSpace(rawSource))
            {
                errors.Add(Awaf.Core.Loc.T("压缩项目路径为空。"));
                skipped++;
                continue;
            }
            string source;
            try { source = PathUtil.NormalizeOrThrow(rawSource); }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T("压缩项目路径无效：") + ex.Message);
                skipped++;
                continue;
            }
            bool isDir = Directory.Exists(source);
            bool isFile = !isDir && File.Exists(source);
            if (!isDir && !isFile)
            {
                errors.Add(Awaf.Core.Loc.T($"找不到“{Path.GetFileName(source)}”。"));
                skipped++;
                continue;
            }
            if (PathUtil.IsDriveRoot(source))
            {
                errors.Add(Awaf.Core.Loc.T("无法压缩驱动器。"));
                skipped++;
                continue;
            }
            try
            {
                FileAttributes attrs = File.GetAttributes(source);
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    skipped++;
                    continue;
                }
            }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T($"无法访问“{Path.GetFileName(source)}”：{FriendlyError(ex)}"));
                skipped++;
                continue;
            }
            if (isFile && string.Equals(source, zipFull, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(Awaf.Core.Loc.T("不能将压缩包自身加入压缩包。"));
                skipped++;
                continue;
            }
            string rawName = Path.GetFileName(Path.TrimEndingDirectorySeparator(source));
            if (string.IsNullOrWhiteSpace(rawName))
            {
                errors.Add(Awaf.Core.Loc.T("无法确定压缩项目的名称。"));
                skipped++;
                continue;
            }
            string rootName = MakeUniqueRootName(SanitizeEntrySegment(rawName), isDir, usedRootNames);
            if (isDir)
            {
                string entryPrefix = rootName + "/";
                if (!AddPlanItem(new ZipPlanItem(source, entryPrefix, IsDirectory: true, 0))) break;
                if (!AddDirectoryTree(new DirectoryInfo(source), entryPrefix)) break;
            }
            else
            {
                long size = 0;
                try { size = new FileInfo(source).Length; } catch { }
                if (!AddPlanItem(new ZipPlanItem(source, rootName, IsDirectory: false, size))) break;
            }
        }

        if (fatal)
        {
            if (!parentExisted) TryDeleteEmptyDirectory(parent);
            string firstError = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("压缩失败。");
            return new ArchiveCreateResult(false, zipFull, 0, 0, 0, skipped, firstError, errors.Count > 0 ? errors.ToArray() : [firstError]);
        }

        if (plan.Count == 0)
        {
            if (!parentExisted) TryDeleteEmptyDirectory(parent);
            string firstError = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("没有可压缩的文件或文件夹。");
            string emptyMessage = errors.Count > 0 ? firstError : (skipped > 0 ? Awaf.Core.Loc.T($"没有可压缩的文件或文件夹，已跳过 {skipped} 项。") : firstError);
            return new ArchiveCreateResult(false, zipFull, 0, 0, 0, skipped, emptyMessage, errors.Count > 0 ? errors.ToArray() : [emptyMessage]);
        }

        long totalBytesPlan = 0;
        foreach (var item in plan)
        {
            if (item.IsDirectory) continue;
            totalBytesPlan += item.Size;
        }
        int totalItems = plan.Count;
        int completed = 0;
        int filesAdded = 0;
        int dirsAdded = 0;
        long bytesWritten = 0;
        long bytesDone = 0;
        bool archiveCreated = false;

        var clock = Stopwatch.StartNew();
        long lastReportMs = -1000;
        void Report(string name, bool force)
        {
            if (progress is null) return;
            long now = clock.ElapsedMilliseconds;
            if (!force && now - lastReportMs < ProgressIntervalMs) return;
            lastReportMs = now;
            progress.Report(new FileOperationProgress(Awaf.Core.Loc.T("压缩"), name, completed, totalItems, bytesDone, totalBytesPlan));
        }

        string tempPath = Path.Combine(parent, ".awaf-zip-" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            ct.ThrowIfCancellationRequested();
            using (var outputFile = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            using (var archive = new ZipArchive(outputFile, ZipArchiveMode.Create, leaveOpen: false))
            {
                byte[] buffer = new byte[BufferSize];
                foreach (var item in plan)
                {
                    ct.ThrowIfCancellationRequested();
                    string displayName = item.IsDirectory
                        ? item.EntryName.TrimEnd('/')
                        : item.EntryName;
                    int slash = displayName.LastIndexOf('/');
                    string shortName = slash >= 0 ? displayName[(slash + 1)..] : displayName;
                    if (shortName.Length == 0) shortName = displayName;

                    bool entryStarted = false;
                    try
                    {
                        if (item.IsDirectory)
                        {
                            ZipArchiveEntry entry = archive.CreateEntry(item.EntryName, options.CompressionLevel);
                            DateTime dirTime;
                            try { dirTime = Directory.GetLastWriteTime(item.SourcePath); }
                            catch { dirTime = DateTime.Now; }
                            TrySetZipTimestamp(entry, dirTime);
                            entryStarted = true;
                            dirsAdded++;
                        }
                        else
                        {
                            using var input = new FileStream(item.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan);
                            ZipArchiveEntry entry = archive.CreateEntry(item.EntryName, options.CompressionLevel);
                            entryStarted = true;
                            DateTime fileTime;
                            try { fileTime = File.GetLastWriteTime(item.SourcePath); }
                            catch { fileTime = DateTime.Now; }
                            TrySetZipTimestamp(entry, fileTime);
                            using var output = entry.Open();
                            long fileBytes = 0;
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                output.Write(buffer, 0, read);
                                fileBytes += read;
                                bytesDone += read;
                                Report(shortName, false);
                            }
                            filesAdded++;
                            bytesWritten += fileBytes;
                        }
                        completed++;
                        Report(shortName, true);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                    {
                        if (entryStarted)
                        {
                            // Data was already partially written into the archive: discard the whole temp archive.
                            errors.Add(Awaf.Core.Loc.T($"压缩“{shortName}”失败：{FriendlyError(ex)}"));
                            fatal = true;
                            break;
                        }
                        errors.Add(Awaf.Core.Loc.T($"无法压缩“{shortName}”：{FriendlyError(ex)}"));
                        skipped++;
                        completed++;
                        Report(shortName, true);
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            if (!fatal && (filesAdded > 0 || dirsAdded > 0))
            {
                if (File.Exists(zipFull))
                {
                    try { File.SetAttributes(zipFull, FileAttributes.Normal); } catch { }
                }
                File.Move(tempPath, zipFull, overwrite: true);
                archiveCreated = true;
            }
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            if (!parentExisted) TryDeleteEmptyDirectory(parent);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            errors.Add(Awaf.Core.Loc.T("无法创建压缩包：") + FriendlyError(ex));
            fatal = true;
            TryDeleteFile(tempPath);
        }
        finally
        {
            if (!archiveCreated) TryDeleteFile(tempPath);
        }

        if (totalItems > 0)
            progress?.Report(new FileOperationProgress(Awaf.Core.Loc.T("压缩"), "", completed, totalItems, bytesDone, totalBytesPlan));

        bool succeeded = !fatal && errors.Count == 0 && archiveCreated;
        string message;
        if (!succeeded)
        {
            string first = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("压缩失败。");
            message = archiveCreated
                ? Awaf.Core.Loc.T($"压缩完成，但出现 {errors.Count} 个问题：{first}")
                : first;
        }
        else if (skipped > 0)
        {
            message = Awaf.Core.Loc.T($"已压缩 {filesAdded} 个文件到“{Path.GetFileName(zipFull)}”，跳过 {skipped} 项。");
        }
        else
        {
            message = Awaf.Core.Loc.T($"已压缩 {filesAdded} 个文件到“{Path.GetFileName(zipFull)}”。");
        }

        if (!archiveCreated && !parentExisted) TryDeleteEmptyDirectory(parent);

        return new ArchiveCreateResult(succeeded, zipFull, filesAdded, dirsAdded, bytesWritten, skipped, message,
            errors.Count > 0 ? errors.ToArray() : (archiveCreated ? [] : [message]));
    }

    // ---- Shared helpers -------------------------------------------------------------------------------

    static bool TryResolveEntryPath(string rawName, string destRoot, out string fullPath, out string error)
    {
        fullPath = "";
        error = "";
        if (string.IsNullOrWhiteSpace(rawName))
        {
            error = Awaf.Core.Loc.T("已跳过名称为空的无效条目。");
            return false;
        }

        string name = rawName.Replace('\\', '/');
        if (name.IndexOf('\0') >= 0)
        {
            error = Awaf.Core.Loc.T($"已跳过包含非法字符的条目“{rawName}”。");
            return false;
        }
        if (name.StartsWith('/'))
        {
            error = Awaf.Core.Loc.T($"已跳过不安全的绝对路径条目“{rawName}”。");
            return false;
        }
        if (name.Length >= 2 && char.IsLetter(name[0]) && name[1] == ':')
        {
            error = Awaf.Core.Loc.T($"已跳过不安全的绝对路径条目“{rawName}”。");
            return false;
        }

        string[] parts = name.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var segments = new List<string>(parts.Length);
        foreach (string part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                error = Awaf.Core.Loc.T($"已跳过可能越出目标文件夹的不安全条目“{rawName}”。");
                return false;
            }
            if (part.Contains(':') || !FileNameValidator.TryValidate(part, out _))
            {
                error = Awaf.Core.Loc.T($"已跳过名称无效的条目“{rawName}”。");
                return false;
            }
            segments.Add(part);
        }
        if (segments.Count == 0)
        {
            error = Awaf.Core.Loc.T($"已跳过无效条目“{rawName}”。");
            return false;
        }

        string relative = string.Join(Path.DirectorySeparatorChar, segments);
        string candidate;
        try
        {
            candidate = Path.GetFullPath(Path.Combine(destRoot, relative));
        }
        catch (Exception ex)
        {
            error = Awaf.Core.Loc.T($"已跳过路径无效的条目“{rawName}”：{ex.Message}");
            return false;
        }

        string destRootTrimmed = Path.TrimEndingDirectorySeparator(destRoot);
        string prefix = destRootTrimmed.EndsWith(Path.DirectorySeparatorChar)
            ? destRootTrimmed
            : destRootTrimmed + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidate, destRootTrimmed, StringComparison.OrdinalIgnoreCase))
        {
            error = Awaf.Core.Loc.T($"已跳过可能越出目标文件夹的不安全条目“{rawName}”。");
            return false;
        }

        fullPath = candidate;
        return true;
    }

    static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => Awaf.Core.Loc.T("没有权限访问该位置。"),
        DirectoryNotFoundException => Awaf.Core.Loc.T("文件夹不存在或已被移动。"),
        PathTooLongException => Awaf.Core.Loc.T("路径过长。"),
        IOException => ex.Message,
        _ => ex.Message,
    };

    static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of a partial temp file.
        }
    }

    static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of a newly created empty destination tree.
        }
    }

    static void TryDeleteEmptyDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
                Directory.Delete(path, recursive: false);
        }
        catch
        {
            // Best-effort cleanup of a directory created by this call.
        }
    }

    static ArchiveExtractResult Failure(string destination, string message) =>
        new(false, destination, 0, 0, 0, 0, message, [message]);
}
