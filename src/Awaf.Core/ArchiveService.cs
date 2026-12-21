using System.Diagnostics;
using System.IO.Compression;

namespace Awaf.Core;

public enum ArchiveConflictPolicy
{
    Rename,
    Overwrite,
    Skip,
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

/// <summary>
/// Safe ZIP extraction without external dependencies (NativeAOT compatible).
/// - Entries that would escape the destination (Zip Slip: rooted paths, drive prefixes, ".." segments)
///   or carry invalid names are skipped and reported in <see cref="ArchiveExtractResult.Errors"/>.
/// - Entry count and total expanded size are validated before any file is written; the actual number of
///   decompressed bytes is also enforced while copying.
/// - Every file is written to a ".part" temp file in the destination directory and moved into place only
///   after a complete copy, so failed or cancelled entries never leave partial files behind.
/// - Completed files are preserved on failures and cancellation; temporary files are always cleaned up,
///   and a destination folder created by this call is removed again when nothing was extracted.
/// </summary>
public static class ArchiveService
{
    const int BufferSize = 80 * 1024;
    const long ProgressIntervalMs = 80;

    sealed record PlannedEntry(ZipArchiveEntry Entry, string RawName, string FullPath, string DisplayName, bool IsDirectory, long Length, bool Unsafe);

    sealed class ArchiveLimitExceededException(string message) : Exception(message);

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

    /// <summary>
    /// Returns a non-existing extraction folder next to the archive (or inside <paramref name="parentDirectory"/>).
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

        string baseName = "";
        try { baseName = Path.GetFileNameWithoutExtension(zipFull); }
        catch { baseName = ""; }
        baseName = (baseName ?? "").Trim();
        if (baseName.Length == 0 || !FileNameValidator.TryValidateFolderName(baseName, out _))
            baseName = "解压文件";

        string candidate = Path.Combine(parent, baseName);
        if (!PathUtil.Exists(candidate)) return candidate;
        return PathUtil.GetUniqueDestination(parent, baseName, isDirectory: true, copyStyle: false);
    }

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
            return Failure(dest, "解压限制设置无效：条目数和总大小上限必须大于 0。");

        if (string.IsNullOrWhiteSpace(zipPath))
            return Failure(dest, "未指定要解压的压缩包。");

        string zipFull;
        try
        {
            zipFull = PathUtil.NormalizeOrThrow(zipPath);
        }
        catch (Exception ex)
        {
            return Failure(dest, "压缩包路径无效：" + ex.Message);
        }
        if (!File.Exists(zipFull))
            return Failure(dest, $"找不到压缩包“{Path.GetFileName(zipFull)}”。");

        try
        {
            dest = PathUtil.NormalizeOrThrow(destinationDirectory ?? "");
        }
        catch (Exception ex)
        {
            return Failure(dest, "解压目标文件夹路径无效：" + ex.Message);
        }
        if (File.Exists(dest))
            return Failure(dest, $"目标位置“{Path.GetFileName(dest)}”是同名文件，无法作为解压文件夹。");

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
            return Failure(dest, "无法读取 ZIP 压缩包：文件已损坏或不是有效的 ZIP 压缩包。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return Failure(dest, "无法读取压缩包：" + FriendlyError(ex));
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
            return Failure(dest, "压缩包为空，没有可解压的内容。");
        if (entries.Count > options.MaxEntries)
            return Failure(dest, $"压缩包包含 {entries.Count} 个条目，超过上限 {options.MaxEntries}，已停止解压。");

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
                    return Failure(dest, $"条目“{raw}”解压后大小（{Formatting.Size(length)}）超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。");
                if (totalDeclared > options.MaxTotalBytes - length)
                    return Failure(dest, $"压缩包解压后总大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。");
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
            string onlyError = errors.Count > 0 ? errors[0] : "压缩包中没有可解压的内容。";
            return new ArchiveExtractResult(false, dest, 0, 0, 0, skipped,
                errors.Count > 1 ? $"没有可安全解压的条目，已跳过 {skipped} 项：{onlyError}" : onlyError,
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
                return Failure(dest, "无法创建解压目标文件夹：" + FriendlyError(ex));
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
            progress.Report(new FileOperationProgress("解压", name, completedCount, totalFiles, doneBytes, totalBytes));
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
                            errors.Add($"无法创建文件夹“{item.DisplayName}”：已存在同名文件。");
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
                        errors.Add($"无法创建文件夹“{item.DisplayName}”：{FriendlyError(ex)}");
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
                        errors.Add($"无法覆盖同名文件夹“{item.DisplayName}”。");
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
                                throw new ArchiveLimitExceededException($"压缩包实际解压大小超过上限（{Formatting.Size(options.MaxTotalBytes)}），已停止解压。");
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
                    errors.Add("无法读取 ZIP 压缩包：文件数据已损坏或格式无效。");
                    fatal = true;
                    break;
                }
                catch (Exception ex)
                {
                    errors.Add($"解压“{item.DisplayName}”失败：{FriendlyError(ex)}");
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
            progress?.Report(new FileOperationProgress("解压", "", completed, totalFiles, bytesDone, totalBytes));

        bool succeeded = !fatal && errors.Count == 0;
        if (!succeeded && !destExisted && filesExtracted == 0)
            TryDeleteDirectory(dest);

        string message;
        if (!succeeded)
        {
            string first = errors.Count > 0 ? errors[0] : "解压失败。";
            message = filesExtracted > 0
                ? $"解压完成，但出现 {errors.Count} 个问题：{first}"
                : first;
        }
        else if (skipped > 0)
        {
            message = filesExtracted > 0 ? $"已解压 {filesExtracted} 个文件，跳过 {skipped} 项。" : $"没有解压文件，跳过 {skipped} 项。";
        }
        else
        {
            message = filesExtracted > 0 ? $"已解压 {filesExtracted} 个文件。" : "压缩包中没有可解压的文件。";
        }

        return new ArchiveExtractResult(succeeded, dest, filesExtracted, dirsCreated, bytesExtracted, skipped, message,
            errors.Count > 0 ? errors.ToArray() : []);
    }

    static bool TryResolveEntryPath(string rawName, string destRoot, out string fullPath, out string error)
    {
        fullPath = "";
        error = "";
        if (string.IsNullOrWhiteSpace(rawName))
        {
            error = "已跳过名称为空的无效条目。";
            return false;
        }

        string name = rawName.Replace('\\', '/');
        if (name.IndexOf('\0') >= 0)
        {
            error = $"已跳过包含非法字符的条目“{rawName}”。";
            return false;
        }
        if (name.StartsWith('/'))
        {
            error = $"已跳过不安全的绝对路径条目“{rawName}”。";
            return false;
        }
        if (name.Length >= 2 && char.IsLetter(name[0]) && name[1] == ':')
        {
            error = $"已跳过不安全的绝对路径条目“{rawName}”。";
            return false;
        }

        string[] parts = name.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var segments = new List<string>(parts.Length);
        foreach (string part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                error = $"已跳过可能越出目标文件夹的不安全条目“{rawName}”。";
                return false;
            }
            if (part.Contains(':') || !FileNameValidator.TryValidate(part, out _))
            {
                error = $"已跳过名称无效的条目“{rawName}”。";
                return false;
            }
            segments.Add(part);
        }
        if (segments.Count == 0)
        {
            error = $"已跳过无效条目“{rawName}”。";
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
            error = $"已跳过路径无效的条目“{rawName}”：{ex.Message}";
            return false;
        }

        string destRootTrimmed = Path.TrimEndingDirectorySeparator(destRoot);
        string prefix = destRootTrimmed.EndsWith(Path.DirectorySeparatorChar)
            ? destRootTrimmed
            : destRootTrimmed + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(candidate, destRootTrimmed, StringComparison.OrdinalIgnoreCase))
        {
            error = $"已跳过可能越出目标文件夹的不安全条目“{rawName}”。";
            return false;
        }

        fullPath = candidate;
        return true;
    }

    static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "没有权限访问该位置。",
        DirectoryNotFoundException => "文件夹不存在或已被移动。",
        PathTooLongException => "路径过长。",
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

    static ArchiveExtractResult Failure(string destination, string message) =>
        new(false, destination, 0, 0, 0, 0, message, [message]);
}
