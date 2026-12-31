using System.Buffers.Binary;
using System.Security.Principal;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Restores files and folders that Windows moved to the Recycle Bin by matching the $I metadata
/// records against the paired $R payloads on the same volume. Pure managed I/O (no shell dialogs).
/// </summary>
public static class RecycleBinRestore
{
    public static Task<FileOperationResult> RestoreAsync(
        IReadOnlyList<string> originalPaths,
        DateTime? deletedAfterUtc = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => RestoreCore(originalPaths, deletedAfterUtc, ct), ct);
    }

    /// <summary>Restores explicit Recycle Bin records rather than resolving them by original path.</summary>
    public static Task<FileOperationResult> RestoreAsync(
        IReadOnlyList<RecycleEntry> entries,
        CancellationToken ct = default)
    {
        return RestoreEntriesAsync(entries, ct);
    }

    sealed record Candidate(string InfoPath, string DataPath, long DeletedFileTime);

    internal readonly record struct RecycleInfoRecord(long Version, long FileSize, long DeletedFileTime, string OriginalPath);

    static FileOperationResult RestoreCore(IReadOnlyList<string> originalPaths, DateTime? deletedAfterUtc, CancellationToken ct)
    {
        var items = new List<FileOperationItem>();
        var errors = new List<string>();
        if (originalPaths is null || originalPaths.Count == 0) return new FileOperationResult(items, errors);
        if (!OperatingSystem.IsWindows())
            return FileOperationResult.Failure(Awaf.Core.Loc.T("回收站仅受 Windows 支持。"));

        long minFileTime = 0;
        if (deletedAfterUtc is { } cutoff)
        {
            try { minFileTime = cutoff.ToUniversalTime().ToFileTimeUtc(); } catch { minFileTime = 0; }
        }

        var targets = new List<(string Original, string Normalized)>(originalPaths.Count);
        foreach (string raw in originalPaths)
        {
            ct.ThrowIfCancellationRequested();
            if (!PathUtil.TryNormalize(raw, null, out string normalized, out string error))
            {
                errors.Add(Awaf.Core.Loc.T($"无法还原“{raw}”：{error}"));
                continue;
            }
            targets.Add((raw, normalized));
        }
        if (targets.Count == 0) return new FileOperationResult(items, errors);

        // The newest matching recycle record per original path, scanned once per distinct volume.
        var best = new Dictionary<string, Candidate>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in targets.Select(t => Path.GetPathRoot(t.Normalized) ?? "").Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            ScanVolume(root, minFileTime, best, ct);
        }

        foreach (var (original, normalized) in targets)
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileName(normalized);
            if (string.IsNullOrEmpty(name)) name = normalized;
            if (!best.TryGetValue(normalized, out var candidate))
            {
                errors.Add(Awaf.Core.Loc.T($"回收站中找不到“{name}”的原始记录。"));
                continue;
            }
            if (PathUtil.Exists(normalized))
            {
                errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：原位置已存在同名项目。"));
                continue;
            }
            try
            {
                string? parent = Path.GetDirectoryName(normalized);
                if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                bool isDirectory = Directory.Exists(candidate.DataPath);
                if (isDirectory) Directory.Move(candidate.DataPath, normalized);
                else File.Move(candidate.DataPath, normalized);
                try { File.Delete(candidate.InfoPath); } catch { }
                items.Add(new FileOperationItem(normalized, normalized, isDirectory));
            }
            catch (Exception ex)
            {
                errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：{DirectoryLister.FriendlyError(ex)}"));
            }
        }
        return new FileOperationResult(items, errors);
    }

    static void ScanVolume(string root, long minFileTime, Dictionary<string, Candidate> best, CancellationToken ct)
    {
        string binRoot = Path.Combine(root, "$Recycle.Bin");
        if (!Directory.Exists(binRoot)) return;

        string currentSid = "";
        try { currentSid = WindowsIdentity.GetCurrent().User?.Value ?? ""; } catch { }

        string[] sidDirectories;
        try { sidDirectories = Directory.GetDirectories(binRoot); }
        catch { return; }
        Array.Sort(sidDirectories, (a, b) => Rank(a).CompareTo(Rank(b)));
        int Rank(string dir) => currentSid.Length > 0 && dir.EndsWith(currentSid, StringComparison.OrdinalIgnoreCase) ? 0 : 1;

        foreach (string sidDir in sidDirectories)
        {
            ct.ThrowIfCancellationRequested();
            string[] infoFiles;
            try { infoFiles = Directory.GetFiles(sidDir, "$I*", SearchOption.TopDirectoryOnly); }
            catch { continue; }
            foreach (string infoPath in infoFiles)
            {
                ct.ThrowIfCancellationRequested();
                string fileName = Path.GetFileName(infoPath);
                if (!fileName.StartsWith("$I", StringComparison.Ordinal)) continue;
                string dataPath = Path.Combine(sidDir, "$R" + fileName[2..]);
                if (!File.Exists(dataPath) && !Directory.Exists(dataPath)) continue;
                if (!TryReadInfo(infoPath, out string originalPath, out long deletedFileTime)) continue;
                if (minFileTime > 0 && deletedFileTime > 0 && deletedFileTime < minFileTime) continue;
                if (!PathUtil.TryNormalize(originalPath, null, out string normalized, out _)) continue;
                if (best.TryGetValue(normalized, out var existing) && existing.DeletedFileTime >= deletedFileTime) continue;
                best[normalized] = new Candidate(infoPath, dataPath, deletedFileTime);
            }
        }
    }

    /// <summary>Parses a Recycle Bin $I metadata file (version 1 fixed buffer or version 2 length-prefixed buffer).</summary>
    internal static bool TryReadInfo(string infoPath, out string originalPath, out long deletedFileTime)
    {
        if (TryReadInfoRecord(infoPath, out RecycleInfoRecord record))
        {
            originalPath = record.OriginalPath;
            deletedFileTime = record.DeletedFileTime;
            return true;
        }
        originalPath = "";
        deletedFileTime = 0;
        return false;
    }

    /// <summary>Parses the full $I header: version, original size, deletion FILETIME and original path.</summary>
    internal static bool TryReadInfoRecord(string infoPath, out RecycleInfoRecord record)
    {
        record = default;
        try
        {
            byte[] bytes = File.ReadAllBytes(infoPath);
            if (bytes.Length < 28) return false;
            long version = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(0, 8));
            long fileSize = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(8, 8));
            long deletedFileTime = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(16, 8));
            string originalPath = "";
            bool parsed = false;

            if (version >= 2)
            {
                int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(24, 4));
                if (length > 0 && 28 + Math.Min(length, (bytes.Length - 28) / 2) * 2 <= bytes.Length)
                {
                    int chars = Math.Min(length, (bytes.Length - 28) / 2);
                    string prefixed = Decode(bytes, 28, chars * 2);
                    if (LooksLikePath(prefixed)) { originalPath = prefixed; parsed = true; }
                }
            }
            if (!parsed)
            {
                string legacy = Decode(bytes, 24, bytes.Length - 24);
                if (LooksLikePath(legacy)) { originalPath = legacy; parsed = true; }
            }
            if (!parsed) return false;
            record = new RecycleInfoRecord(version, fileSize, deletedFileTime, originalPath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Restores explicit Recycle Bin entries by moving each $R payload back to its original location and
    /// deleting the paired $I record. Conflicts are reported per entry; the remaining entries still restore.
    /// </summary>
    public static Task<FileOperationResult> RestoreEntriesAsync(
        IReadOnlyList<RecycleEntry> entries,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var items = new List<FileOperationItem>();
            var errors = new List<string>();
            if (entries is null || entries.Count == 0) return new FileOperationResult(items, errors);
            if (!OperatingSystem.IsWindows())
                return FileOperationResult.Failure(Awaf.Core.Loc.T("回收站仅受 Windows 支持。"));

            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                string rawOriginal = entry.OriginalPath ?? "";
                string name = string.IsNullOrWhiteSpace(entry.Name) ? Path.GetFileName(rawOriginal.TrimEnd('\\', '/')) : entry.Name;
                if (string.IsNullOrEmpty(name)) name = rawOriginal;
                if (!PathUtil.TryNormalize(rawOriginal, null, out string normalized, out string normalizeError))
                {
                    errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：{normalizeError}"));
                    continue;
                }
                string dataPath = entry.PayloadPath ?? "";
                bool payloadExists = dataPath.Length > 0 && (File.Exists(dataPath) || Directory.Exists(dataPath));
                if (entry.Status != RecycleEntryStatus.Ready || !payloadExists)
                {
                    errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：回收站中的文件已不存在。"));
                    continue;
                }
                if (PathUtil.Exists(normalized))
                {
                    errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：原位置已存在同名项目。"));
                    continue;
                }
                try
                {
                    string? parent = Path.GetDirectoryName(normalized);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    bool isDirectory = Directory.Exists(dataPath);
                    if (isDirectory) Directory.Move(dataPath, normalized);
                    else File.Move(dataPath, normalized);
                    try { File.Delete(entry.InfoPath); } catch { }
                    items.Add(new FileOperationItem(normalized, normalized, isDirectory));
                }
                catch (Exception ex)
                {
                    errors.Add(Awaf.Core.Loc.T($"无法还原“{name}”：{DirectoryLister.FriendlyError(ex)}"));
                }
            }
            return new FileOperationResult(items, errors);
        }, ct);
    }

    static string Decode(byte[] bytes, int offset, int byteCount)
    {
        if (byteCount <= 0) return "";
        string text = Encoding.Unicode.GetString(bytes, offset, byteCount);
        int nul = text.IndexOf('\0');
        if (nul >= 0) text = text[..nul];
        return text.Trim();
    }

    static bool LooksLikePath(string value) =>
        value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' && (value[2] == '\\' || value[2] == '/');
}
