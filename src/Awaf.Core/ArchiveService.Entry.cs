using System.Formats.Tar;
using System.IO.Compression;

namespace Awaf.Core;

/// <summary>Result of extracting a single archive entry to an explicit destination file.</summary>
public sealed record ArchiveEntryExtractResult(
    bool Succeeded,
    string ArchivePath,
    string EntryPath,
    string DestinationPath,
    long BytesWritten,
    string Message,
    bool NotFound = false);

public static partial class ArchiveService
{
    /// <summary>Default size cap for single-entry extraction (preview / shell open callers pass tighter caps).</summary>
    public const long DefaultEntryExtractMaxBytes = 64L * 1024 * 1024;

    /// <summary>
    /// Extracts one archive entry (ZIP, TAR, TAR.GZ/TGZ or single-file GZ) to
    /// <paramref name="destinationFile"/> without touching any other entry.
    /// - The entry path is normalized/validated exactly like full extraction (no traversal, no rooted paths).
    /// - The entry is matched by its exact normalized inner path; directories, TAR symlinks/special entries are rejected.
    /// - The declared size and the actual decompressed byte count are bounded by <paramref name="maxBytes"/>.
    /// - Data is written to a ".part" temp file next to the destination and moved into place only after a complete copy.
    /// </summary>
    public static ArchiveEntryExtractResult ExtractEntry(
        string archivePath,
        string entryPath,
        string destinationFile,
        long maxBytes = DefaultEntryExtractMaxBytes,
        CancellationToken ct = default)
    {
        string rawDest = destinationFile ?? "";
        if (maxBytes < 1) return EntryFailure(archivePath ?? "", entryPath ?? "", rawDest, Awaf.Core.Loc.T("条目大小上限必须大于 0。"));
        if (string.IsNullOrWhiteSpace(archivePath)) return EntryFailure("", entryPath ?? "", rawDest, Awaf.Core.Loc.T("未指定要读取的压缩包。"));
        if (string.IsNullOrWhiteSpace(entryPath)) return EntryFailure(archivePath, "", rawDest, Awaf.Core.Loc.T("未指定要提取的条目。"));

        string archiveFull;
        try { archiveFull = PathUtil.NormalizeOrThrow(archivePath); }
        catch (Exception ex) { return EntryFailure(archivePath, entryPath, rawDest, Awaf.Core.Loc.T("压缩包路径无效：") + ex.Message); }
        if (Directory.Exists(archiveFull))
            return EntryFailure(archiveFull, entryPath, rawDest, Awaf.Core.Loc.T($"路径“{Path.GetFileName(archiveFull)}”是文件夹，不是压缩包。"));
        if (!File.Exists(archiveFull))
            return EntryFailure(archiveFull, entryPath, rawDest, Awaf.Core.Loc.T($"找不到压缩包“{Path.GetFileName(archiveFull)}”。"), notFound: true);
        if (!TryNormalizeArchiveEntryPath(entryPath, out string normalizedEntry))
            return EntryFailure(archiveFull, entryPath, rawDest, Awaf.Core.Loc.T($"条目路径“{entryPath}”无效。"));

        string destFull;
        try { destFull = PathUtil.NormalizeOrThrow(rawDest); }
        catch (Exception ex) { return EntryFailure(archiveFull, normalizedEntry, rawDest, Awaf.Core.Loc.T("提取目标路径无效：") + ex.Message); }
        if (Directory.Exists(destFull))
            return EntryFailure(archiveFull, normalizedEntry, destFull, Awaf.Core.Loc.T($"目标位置“{Path.GetFileName(destFull)}”是文件夹，无法写入文件。"));
        if (IsSystemArchiveName(archiveFull))
        {
            ct.ThrowIfCancellationRequested();
            return ExtractSystemArchiveEntry(archiveFull, normalizedEntry, destFull, maxBytes, ct);
        }

        ArchiveFormat? format = DetectFormatByExtension(archiveFull);
        try { format ??= SniffFormat(archiveFull); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, normalizedEntry, destFull, Awaf.Core.Loc.T("无法读取压缩包：") + FriendlyError(ex));
        }
        if (format is null)
            return EntryFailure(archiveFull, normalizedEntry, destFull, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。"));

        ct.ThrowIfCancellationRequested();
        try
        {
            return format.Value switch
            {
                ArchiveFormat.Zip => ExtractZipEntry(archiveFull, normalizedEntry, destFull, maxBytes, ct),
                ArchiveFormat.Tar => ExtractTarEntry(archiveFull, ArchiveFormat.Tar, normalizedEntry, destFull, maxBytes, ct),
                ArchiveFormat.TarGz => ExtractTarEntry(archiveFull, ArchiveFormat.TarGz, normalizedEntry, destFull, maxBytes, ct),
                ArchiveFormat.GZip => ExtractGZipEntry(archiveFull, normalizedEntry, destFull, maxBytes, ct),
                _ => EntryFailure(archiveFull, normalizedEntry, destFull, Awaf.Core.Loc.T("不支持的压缩格式：仅支持 ZIP、TAR、TAR.GZ/TGZ 和 GZ 压缩包。")),
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, normalizedEntry, destFull, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
    }

    /// <summary>Background-thread wrapper around <see cref="ExtractEntry"/>.</summary>
    public static Task<ArchiveEntryExtractResult> ExtractEntryAsync(
        string archivePath,
        string entryPath,
        string destinationFile,
        long maxBytes = DefaultEntryExtractMaxBytes,
        CancellationToken ct = default)
        => Task.Run(() => ExtractEntry(archivePath, entryPath, destinationFile, maxBytes, ct), ct);

    static ArchiveEntryExtractResult EntryFailure(string archivePath, string entryPath, string destination, string message, bool notFound = false) =>
        new(false, archivePath, entryPath, destination, 0, message, notFound);

    static bool TryNormalizeArchiveEntryPath(string? raw, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string probeRoot = Path.Combine(Path.GetTempPath(), "awaf-entry-root");
        if (!TryResolveEntryPath(raw, probeRoot, out string resolved, out _)) return false;
        string relative = Path.GetRelativePath(probeRoot, resolved).Replace('\\', '/');
        if (relative.Length == 0 || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal)) return false;
        normalized = relative;
        return true;
    }

    static ArchiveEntryExtractResult ExtractZipEntry(string archiveFull, string entryPath, string destination, long maxBytes, CancellationToken ct)
    {
        try
        {
            using var stream = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            ZipArchiveEntry? match = null;
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                string raw = entry.FullName ?? "";
                if (raw.EndsWith('/') || raw.EndsWith('\\')) continue;
                if (!TryNormalizeArchiveEntryPath(raw, out string candidate)) continue;
                if (string.Equals(candidate, entryPath, StringComparison.Ordinal)) { match = entry; break; }
            }
            if (match is null)
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"归档中找不到条目“{entryPath}”。"), notFound: true);
            long declared = match.Length;
            if (declared < 0) declared = 0;
            if (declared > maxBytes)
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”大小为 {Formatting.Size(declared)}，超过上限 {Formatting.Size(maxBytes)}。"));
            return CopyEntryToFile(archiveFull, entryPath, destination, declared, maxBytes, match.Open(), match.LastWriteTime.LocalDateTime, ct);
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("无法读取 ZIP 压缩包：文件已损坏或不是有效的 ZIP 压缩包。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
    }

    static ArchiveEntryExtractResult ExtractTarEntry(string archiveFull, ArchiveFormat format, string entryPath, string destination, long maxBytes, CancellationToken ct)
    {
        string label = format == ArchiveFormat.TarGz ? "TAR.GZ" : "TAR";
        string corruptMessage = Awaf.Core.Loc.T($"无法读取 {label} 压缩包：文件已损坏或不是有效的 {label} 归档。");
        try
        {
            using var file = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Stream rawStream = OpenTarStream(file, format);
            using var reader = new TarReader(rawStream, leaveOpen: false);
            TarEntry? entry;
            while ((entry = reader.GetNextEntry(copyData: false)) is not null)
            {
                ct.ThrowIfCancellationRequested();
                TarEntryType type = entry.EntryType;
                if (type is TarEntryType.GlobalExtendedAttributes or TarEntryType.ExtendedAttributes) continue;
                string raw = entry.Name ?? "";
                if (type is TarEntryType.Directory && IsTarRootMarker(raw))
                {
                    DrainEntry(entry, ct);
                    continue;
                }
                if (!TryNormalizeArchiveEntryPath(raw, out string candidate))
                {
                    DrainEntry(entry, ct);
                    continue;
                }
                if (!string.Equals(candidate, entryPath, StringComparison.Ordinal))
                {
                    DrainEntry(entry, ct);
                    continue;
                }
                bool isDir = type is TarEntryType.Directory;
                bool isRegular = type is TarEntryType.RegularFile or TarEntryType.V7RegularFile or TarEntryType.ContiguousFile;
                if (isDir)
                    return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”是文件夹，无法作为文件提取。"));
                if (!isRegular)
                    return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”是符号链接或特殊条目，出于安全考虑不会提取。"));
                long length = entry.Length;
                if (length < 0) length = 0;
                if (length > maxBytes)
                {
                    DrainEntry(entry, ct);
                    return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”大小为 {Formatting.Size(length)}，超过上限 {Formatting.Size(maxBytes)}。"));
                }
                Stream? data = entry.DataStream;
                using (data)
                    return CopyEntryToFile(archiveFull, entryPath, destination, length, maxBytes, data ?? Stream.Null, entry.ModificationTime.LocalDateTime, ct);
            }
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"归档中找不到条目“{entryPath}”。"), notFound: true);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or FormatException)
        {
            return EntryFailure(archiveFull, entryPath, destination, corruptMessage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
    }

    static ArchiveEntryExtractResult ExtractGZipEntry(string archiveFull, string entryPath, string destination, long maxBytes, CancellationToken ct)
    {
        string entryName = GetArchiveBaseName(archiveFull);
        if (entryName.Length == 0) entryName = Path.GetFileName(archiveFull);
        if (!TryNormalizeArchiveEntryPath(entryName, out string candidate) || !string.Equals(candidate, entryPath, StringComparison.Ordinal))
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"归档中找不到条目“{entryPath}”。"), notFound: true);
        try
        {
            using (var probe = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                Span<byte> magic = stackalloc byte[2];
                if (probe.ReadAtLeast(magic, 2, throwOnEndOfStream: false) < 2 || magic[0] != 0x1F || magic[1] != 0x8B)
                    return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"));
            }
            if (!TryReadGZipTrailer(archiveFull, out _, out uint expectedSize))
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"));
            if (expectedSize > maxBytes)
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”大小为 {Formatting.Size(expectedSize)}，超过上限 {Formatting.Size(maxBytes)}。"));
            string? parent = Path.GetDirectoryName(destination);
            if (string.IsNullOrEmpty(parent)) return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取目标路径无效。"));
            if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
            string tempPath = Path.Combine(parent, ".awaf-entry-" + Guid.NewGuid().ToString("N") + ".part");
            long written = 0;
            try
            {
                using (var file = new FileStream(archiveFull, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var input = new GZipStream(file, CompressionMode.Decompress, leaveOpen: false))
                using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
                {
                    byte[] buffer = new byte[BufferSize];
                    uint crc = 0xFFFFFFFF;
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        written += read;
                        if (written > maxBytes)
                            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”超过大小上限（{Formatting.Size(maxBytes)}）。"));
                        crc = UpdateCrc32(crc, buffer, 0, read);
                        output.Write(buffer, 0, read);
                    }
                    if (!TryVerifyGZipIntegrity(archiveFull, crc ^ 0xFFFFFFFF, written))
                        return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"));
                }
                ct.ThrowIfCancellationRequested();
                if (File.Exists(destination))
                {
                    try { File.SetAttributes(destination, FileAttributes.Normal); } catch { }
                }
                File.Move(tempPath, destination, overwrite: true);
                tempPath = "";
                return new ArchiveEntryExtractResult(true, archiveFull, entryPath, destination, written, Awaf.Core.Loc.T($"已提取“{entryPath}”。"));
            }
            finally
            {
                if (tempPath.Length > 0) TryDeleteFile(tempPath);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (InvalidDataException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("无法读取 GZ 压缩文件：文件已损坏或不是有效的 GZIP 压缩文件。"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
    }

    static ArchiveEntryExtractResult CopyEntryToFile(
        string archiveFull,
        string entryPath,
        string destination,
        long expectedLength,
        long maxBytes,
        Stream input,
        DateTime lastWrite,
        CancellationToken ct)
    {
        string? tempPath = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            string? parent = Path.GetDirectoryName(destination);
            if (string.IsNullOrEmpty(parent)) return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取目标路径无效。"));
            if (!Directory.Exists(parent)) Directory.CreateDirectory(parent);
            tempPath = Path.Combine(parent, ".awaf-entry-" + Guid.NewGuid().ToString("N") + ".part");
            long written = 0;
            using (input)
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            {
                byte[] buffer = new byte[BufferSize];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    written += read;
                    if (written > maxBytes)
                        return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”超过大小上限（{Formatting.Size(maxBytes)}）。"));
                    output.Write(buffer, 0, read);
                }
            }
            if (expectedLength >= 0 && written != expectedLength)
                return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T($"条目“{entryPath}”数据不完整或已损坏。"));
            ct.ThrowIfCancellationRequested();
            if (lastWrite != DateTime.MinValue && lastWrite.Year >= 1980)
            {
                try { File.SetLastWriteTime(tempPath, lastWrite); } catch { }
            }
            if (File.Exists(destination))
            {
                try { File.SetAttributes(destination, FileAttributes.Normal); } catch { }
            }
            File.Move(tempPath, destination, overwrite: true);
            tempPath = null;
            return new ArchiveEntryExtractResult(true, archiveFull, entryPath, destination, written, Awaf.Core.Loc.T($"已提取“{entryPath}”。"));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidDataException)
        {
            return EntryFailure(archiveFull, entryPath, destination, Awaf.Core.Loc.T("提取条目失败：") + FriendlyError(ex));
        }
        finally
        {
            if (tempPath is not null) TryDeleteFile(tempPath);
        }
    }
}
