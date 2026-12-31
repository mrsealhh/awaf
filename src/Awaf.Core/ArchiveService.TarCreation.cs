using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Awaf.Core;

public static partial class ArchiveService
{
    // ---- TAR / TAR.GZ creation (USTAR + PAX long paths, dependency-free) ----------------------------

    const long MaxTarEntrySize = 0x1FFFFFFFFL; // 8 GiB - 1, largest value representable in the USTAR size field
    const int MaxTarPathBytes = 65535;

    #pragma warning disable CA1068 // Optional gate trails the token to preserve source-compatible parameter order.
    /// <summary>Creates a new TAR archive (USTAR) from files and directories.</summary>
    public static Task<ArchiveCreateResult> CreateTarAsync(
        IReadOnlyList<string> sourcePaths,
        string tarPath,
        ArchiveCreateOptions? options = null,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
        => CreateArchiveAsync(sourcePaths, tarPath, ArchiveFormat.Tar, options, progress, ct, gate);

    /// <summary>Creates a new gzip-compressed TAR (TAR.GZ) archive from files and directories.</summary>
    public static Task<ArchiveCreateResult> CreateTarGzAsync(
        IReadOnlyList<string> sourcePaths,
        string tarGzPath,
        ArchiveCreateOptions? options = null,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
        => CreateArchiveAsync(sourcePaths, tarGzPath, ArchiveFormat.TarGz, options, progress, ct, gate);

    /// <summary>
    /// Creates an archive in the requested format (ZIP, TAR or TAR.GZ). All formats write a temporary
    /// ".part" file next to the destination and move it into place only after the archive is complete;
    /// cancellation or failure removes the temporary file.
    /// </summary>
    public static Task<ArchiveCreateResult> CreateArchiveAsync(
        IReadOnlyList<string> sourcePaths,
        string archivePath,
        ArchiveFormat format,
        ArchiveCreateOptions? options = null,
        IProgress<FileOperationProgress>? progress = null,
        CancellationToken ct = default,
        OperationPauseGate? gate = null)
    {
        options ??= new ArchiveCreateOptions();
        return Task.Run(() => format switch
        {
            ArchiveFormat.Zip => CreateZipCore(sourcePaths, archivePath, options, progress, ct),
            ArchiveFormat.Tar => CreateTarCore(sourcePaths, archivePath, ArchiveFormat.Tar, options, progress, ct, gate),
            ArchiveFormat.TarGz => CreateTarCore(sourcePaths, archivePath, ArchiveFormat.TarGz, options, progress, ct, gate),
            _ => CreateFailure(archivePath ?? "", Awaf.Core.Loc.T("不支持的创建格式：仅支持 ZIP、TAR 和 TAR.GZ 压缩包。")) with { Format = format },
        }, ct);
    }

    static ArchiveCreateResult CreateTarCore(
        IReadOnlyList<string> sourcePaths,
        string archivePath,
        ArchiveFormat format,
        ArchiveCreateOptions options,
        IProgress<FileOperationProgress>? progress,
        CancellationToken ct,
        OperationPauseGate? gate)
    #pragma warning restore CA1068
    {
        string label = format == ArchiveFormat.TarGz ? "TAR.GZ" : "TAR";
        string rawArchive = archivePath ?? "";
        if (options.MaxEntries < 1)
            return CreateFailure(rawArchive, Awaf.Core.Loc.T("压缩限制设置无效：条目数上限必须大于 0。")) with { Format = format };
        if (sourcePaths is null || sourcePaths.Count == 0)
            return CreateFailure(rawArchive, Awaf.Core.Loc.T("未选择要压缩的文件或文件夹。")) with { Format = format };

        string archiveFull;
        try
        {
            archiveFull = PathUtil.NormalizeOrThrow(archivePath ?? "");
        }
        catch (Exception ex)
        {
            return CreateFailure(rawArchive, Awaf.Core.Loc.T("压缩包保存路径无效：") + ex.Message) with { Format = format };
        }
        if (Directory.Exists(archiveFull))
            return CreateFailure(archiveFull, Awaf.Core.Loc.T($"目标位置“{Path.GetFileName(archiveFull)}”是文件夹，无法创建压缩包。")) with { Format = format };

        string parent;
        try { parent = Path.GetDirectoryName(archiveFull) ?? ""; }
        catch (Exception ex) { return CreateFailure(archiveFull, Awaf.Core.Loc.T("无法确定压缩包保存位置：") + ex.Message) with { Format = format }; }
        if (parent.Length == 0)
            return CreateFailure(archiveFull, Awaf.Core.Loc.T("无法确定压缩包保存位置。")) with { Format = format };

        ct.ThrowIfCancellationRequested();
        Checkpoint(gate, ct);

        bool parentExisted = Directory.Exists(parent);
        if (!parentExisted)
        {
            try { Directory.CreateDirectory(parent); }
            catch (Exception ex)
            {
                return CreateFailure(archiveFull, Awaf.Core.Loc.T("无法创建压缩包保存位置：") + FriendlyError(ex)) with { Format = format };
            }
        }

        var plan = new List<ZipPlanItem>();
        var errors = new List<string>();
        var usedRootNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        bool fatal = false;

        bool AddPlanItem(ZipPlanItem item)
        {
            ct.ThrowIfCancellationRequested();
            if (Encoding.UTF8.GetByteCount(item.EntryName) > MaxTarPathBytes)
            {
                errors.Add(Awaf.Core.Loc.T($"路径“{item.EntryName}”过长，已跳过。"));
                skipped++;
                return true;
            }
            if (!item.IsDirectory && item.Size > MaxTarEntrySize)
            {
                errors.Add(Awaf.Core.Loc.T($"文件“{item.EntryName.TrimEnd('/')}”超过 TAR 单条目 8 GiB 上限，已跳过。"));
                skipped++;
                return true;
            }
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
            Checkpoint(gate, ct);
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
                Checkpoint(gate, ct);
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
                    // Symlinks/junctions are never followed or archived (prevents loops and outside targets).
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
                    if (string.Equals(filePath, archiveFull, StringComparison.OrdinalIgnoreCase))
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
            Checkpoint(gate, ct);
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
                    errors.Add(Awaf.Core.Loc.T($"已跳过符号链接或重解析点“{Path.GetFileName(source)}”。"));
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
            if (isFile && string.Equals(source, archiveFull, StringComparison.OrdinalIgnoreCase))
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
            return new ArchiveCreateResult(false, archiveFull, 0, 0, 0, skipped, firstError,
                errors.Count > 0 ? errors.ToArray() : [firstError]) { Format = format };
        }

        if (plan.Count == 0)
        {
            if (!parentExisted) TryDeleteEmptyDirectory(parent);
            string firstError = errors.Count > 0 ? errors[0] : Awaf.Core.Loc.T("没有可压缩的文件或文件夹。");
            string emptyMessage = errors.Count > 0 ? firstError : (skipped > 0 ? Awaf.Core.Loc.T($"没有可压缩的文件或文件夹，已跳过 {skipped} 项。") : firstError);
            return new ArchiveCreateResult(false, archiveFull, 0, 0, 0, skipped, emptyMessage,
                errors.Count > 0 ? errors.ToArray() : [emptyMessage]) { Format = format };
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

        string tempPath = Path.Combine(parent, ".awaf-tar-" + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            Checkpoint(gate, ct);
            using (var outputFile = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.SequentialScan))
            using (Stream archive = format == ArchiveFormat.TarGz
                ? new GZipStream(outputFile, options.CompressionLevel, leaveOpen: false)
                : outputFile)
            {
                byte[] buffer = new byte[BufferSize];
                bool leaveOpenForGzip = format == ArchiveFormat.TarGz;
                foreach (var item in plan)
                {
                    Checkpoint(gate, ct);
                    string displayName = item.IsDirectory ? item.EntryName.TrimEnd('/') : item.EntryName;
                    int slash = displayName.LastIndexOf('/');
                    string shortName = slash >= 0 ? displayName[(slash + 1)..] : displayName;
                    if (shortName.Length == 0) shortName = displayName;

                    bool entryStarted = false;
                    try
                    {
                        if (item.IsDirectory)
                        {
                            DateTime dirTime;
                            try { dirTime = Directory.GetLastWriteTime(item.SourcePath); }
                            catch { dirTime = DateTime.Now; }
                            entryStarted = true;
                            WriteTarEntry(archive, item.EntryName, isDirectory: true, 0, ToUnixSeconds(dirTime), ct);
                            dirsAdded++;
                        }
                        else
                        {
                            using var input = new FileStream(item.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan);
                            DateTime fileTime;
                            try { fileTime = File.GetLastWriteTime(item.SourcePath); }
                            catch { fileTime = DateTime.Now; }
                            long mtime = ToUnixSeconds(fileTime);
                            entryStarted = true;
                            WriteTarEntry(archive, item.EntryName, isDirectory: false, item.Size, mtime, ct);

                            long remaining = item.Size;
                            long fileBytes = 0;
                            while (remaining > 0)
                            {
                                Checkpoint(gate, ct);
                                int want = (int)Math.Min(buffer.Length, remaining);
                                int read = input.Read(buffer, 0, want);
                                if (read <= 0) break;
                                Checkpoint(gate, ct);
                                archive.Write(buffer, 0, read);
                                remaining -= read;
                                fileBytes += read;
                                bytesDone += read;
                                Report(shortName, false);
                            }
                            if (remaining != 0)
                            {
                                errors.Add(Awaf.Core.Loc.T($"压缩“{shortName}”失败：文件在压缩过程中缩短或发生了变化。"));
                                fatal = true;
                                break;
                            }
                            if (input.ReadByte() >= 0)
                            {
                                errors.Add(Awaf.Core.Loc.T($"压缩“{shortName}”失败：文件在压缩过程中增长或发生了变化。"));
                                fatal = true;
                                break;
                            }
                            WriteZeros(archive, PaddingFor(item.Size), ct);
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

                if (!fatal)
                {
                    Checkpoint(gate, ct);
                    WriteZeros(archive, TarEndBlocks * 512L, ct);
                    archive.Flush();
                    if (!leaveOpenForGzip) outputFile.Flush(true);
                }
            }

            Checkpoint(gate, ct);
            if (!fatal && (filesAdded > 0 || dirsAdded > 0))
            {
                if (File.Exists(archiveFull))
                {
                    try { File.SetAttributes(archiveFull, FileAttributes.Normal); } catch { }
                }
                File.Move(tempPath, archiveFull, overwrite: true);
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
            message = Awaf.Core.Loc.T($"已压缩 {filesAdded} 个文件到“{Path.GetFileName(archiveFull)}”({label})，跳过 {skipped} 项。");
        }
        else
        {
            message = Awaf.Core.Loc.T($"已压缩 {filesAdded} 个文件到“{Path.GetFileName(archiveFull)}”({label})。");
        }

        if (!archiveCreated && !parentExisted) TryDeleteEmptyDirectory(parent);

        return new ArchiveCreateResult(succeeded, archiveFull, filesAdded, dirsAdded, bytesWritten, skipped, message,
            errors.Count > 0 ? errors.ToArray() : (archiveCreated ? [] : [message])) { Format = format };
    }

    const int TarEndBlocks = 2;

    static long PaddingFor(long size)
    {
        long remainder = size % 512;
        return remainder == 0 ? 0 : 512 - remainder;
    }

    static long ToUnixSeconds(DateTime value)
    {
        long seconds;
        try
        {
            DateTime utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            seconds = new DateTimeOffset(utc).ToUnixTimeSeconds();
        }
        catch
        {
            seconds = 0;
        }
        if (seconds < 0) seconds = 0;
        const long maxOctal11 = 0x1FFFFFFFFL;
        if (seconds > maxOctal11) seconds = maxOctal11;
        return seconds;
    }

    static void WriteZeros(Stream output, long count, CancellationToken ct)
    {
        if (count <= 0) return;
        byte[] zeros = new byte[(int)Math.Min(count, 512)];
        while (count > 0)
        {
            ct.ThrowIfCancellationRequested();
            int chunk = (int)Math.Min(zeros.Length, count);
            output.Write(zeros, 0, chunk);
            count -= chunk;
        }
    }

    static void WriteTarEntry(Stream output, string entryName, bool isDirectory, long size, long mtimeSeconds, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        byte[] pathBytes = Encoding.UTF8.GetBytes(entryName);
        byte[] name;
        byte[] prefix;
        if (pathBytes.Length <= 100)
        {
            name = pathBytes;
            prefix = [];
        }
        else if (!TrySplitUstarName(pathBytes, out name, out prefix))
        {
            // PAX extended header carries the full UTF-8 path; USTAR header keeps a short safe placeholder.
            byte[] paxRecord = BuildPaxPathRecord(pathBytes);
            byte[] paxName = Encoding.ASCII.GetBytes("PaxHeaders");
            WriteTarHeader(output, paxName, [], (byte)'x', paxRecord.Length, mtimeSeconds);
            output.Write(paxRecord, 0, paxRecord.Length);
            WriteZeros(output, PaddingFor(paxRecord.Length), ct);
            name = Encoding.ASCII.GetBytes(isDirectory ? "PaxEntry/" : "PaxEntry");
            prefix = [];
        }
        WriteTarHeader(output, name, prefix, isDirectory ? (byte)'5' : (byte)'0', isDirectory ? 0 : size, mtimeSeconds);
    }

    static bool TrySplitUstarName(byte[] path, out byte[] name, out byte[] prefix)
    {
        name = [];
        prefix = [];
        for (int i = path.Length - 1; i > 0; i--)
        {
            if (path[i] != (byte)'/') continue;
            int nameLength = path.Length - i - 1;
            if (nameLength <= 0 || nameLength > 100) continue;
            if (i > 155) continue;
            prefix = path[..i];
            name = path[(i + 1)..];
            return true;
        }
        return false;
    }

    static byte[] BuildPaxPathRecord(byte[] pathBytes)
    {
        byte[] head = Encoding.ASCII.GetBytes(" path=");
        int baseLength = head.Length + pathBytes.Length + 1; // trailing '\n'
        int digits = 1;
        int total = baseLength + digits;
        for (int i = 0; i < 8; i++)
        {
            int nextDigits = total.ToString(CultureInfo.InvariantCulture).Length;
            if (nextDigits == digits) break;
            digits = nextDigits;
            total = baseLength + digits;
        }
        string prefix = total.ToString(CultureInfo.InvariantCulture);
        byte[] record = new byte[total];
        int pos = 0;
        for (int i = 0; i < prefix.Length; i++) record[pos++] = (byte)prefix[i];
        head.CopyTo(record, pos);
        pos += head.Length;
        pathBytes.CopyTo(record, pos);
        pos += pathBytes.Length;
        record[pos] = (byte)'\n';
        return record;
    }

    static void WriteTarHeader(Stream output, byte[] name, byte[] prefix, byte typeflag, long size, long mtimeSeconds)
    {
        Span<byte> header = stackalloc byte[512];
        header.Clear();
        int nameLength = Math.Min(name.Length, 100);
        name.AsSpan(0, nameLength).CopyTo(header[..100]);
        if (prefix.Length > 0)
        {
            int prefixLength = Math.Min(prefix.Length, 155);
            prefix.AsSpan(0, prefixLength).CopyTo(header.Slice(345, 155));
        }
        WriteTarOctal(header.Slice(100, 8), typeflag == (byte)'5' ? 0x1ED : 0x1A4); // 0755 dirs / 0644 files
        WriteTarOctal(header.Slice(108, 8), 0);
        WriteTarOctal(header.Slice(116, 8), 0);
        WriteTarOctal(header.Slice(124, 12), size);
        WriteTarOctal(header.Slice(136, 12), mtimeSeconds);
        header[156] = typeflag;
        header[257] = (byte)'u';
        header[258] = (byte)'s';
        header[259] = (byte)'t';
        header[260] = (byte)'a';
        header[261] = (byte)'r';
        header[262] = 0;
        header[263] = (byte)'0';
        header[264] = (byte)'0';
        WriteTarOctal(header.Slice(329, 8), 0);
        WriteTarOctal(header.Slice(337, 8), 0);
        for (int i = 148; i < 156; i++) header[i] = (byte)' ';
        int sum = 0;
        for (int i = 0; i < 512; i++) sum += header[i];
        WriteTarChecksum(header.Slice(148, 8), sum);
        output.Write(header);
    }

    static void WriteTarOctal(Span<byte> field, long value)
    {
        field.Clear();
        if (value < 0) value = 0;
        for (int i = field.Length - 2; i >= 0; i--)
        {
            field[i] = (byte)('0' + (int)(value & 7));
            value >>= 3;
        }
        field[^1] = 0;
    }

    static void WriteTarChecksum(Span<byte> field, int sum)
    {
        field.Clear();
        for (int i = 5; i >= 0; i--)
        {
            field[i] = (byte)('0' + (sum & 7));
            sum >>= 3;
        }
        field[6] = 0;
        field[7] = (byte)' ';
    }
}
