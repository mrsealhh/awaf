using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Awaf.Core;

/// <summary>
/// Atomic JSON persistence and recovery for <see cref="OperationJournal"/> files.
/// Journals live under a configurable directory (default <c>%LOCALAPPDATA%\Awaf\ops</c>);
/// corrupt, unsupported or oversized files are ignored safely so startup never fails.
/// </summary>
public sealed class OperationJournalService
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxJournalBytes = 4 * 1024 * 1024;
    public const int MaxItems = 100_000;
    const string TempPartPattern = ".awaf-copy-*.part";

    static readonly EnumerationOptions s_scanOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        RecurseSubdirectories = true,
        ReturnSpecialDirectories = false,
    };

    readonly object _gate = new();

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Awaf", "ops");

    public string DirectoryPath { get; }

    public OperationJournalService(string? directory = null)
    {
        DirectoryPath = string.IsNullOrWhiteSpace(directory)
            ? DefaultDirectory
            : Path.GetFullPath(directory);
    }

    public string JournalPath(string id) => Path.Combine(DirectoryPath, id + ".json");

    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 128) return false;
        foreach (char c in id)
        {
            if (!char.IsLetterOrDigit(c) && c != '-' && c != '_') return false;
        }
        return true;
    }

    public OperationJournal Begin(
        OperationJournalKind kind,
        string destinationDirectory,
        IReadOnlyList<OperationJournalItem> items,
        long totalBytes = 0)
    {
        var now = DateTimeOffset.UtcNow;
        var journal = new OperationJournal
        {
            SchemaVersion = CurrentSchemaVersion,
            Id = Guid.NewGuid().ToString("N"),
            Kind = kind,
            DestinationDirectory = destinationDirectory ?? "",
            Status = OperationJournalStatus.InProgress,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            TotalBytes = Math.Max(0, totalBytes),
            Items = items is null ? [] : items.Where(i => i is not null).Select(i => i.Clone()).ToList(),
        };
        journal.Normalize();
        Save(journal);
        return journal;
    }

    public bool Save(OperationJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (!IsValidId(journal.Id)) return false;
        lock (_gate)
        {
            string temp = JournalPath(journal.Id) + ".tmp";
            try
            {
                journal.Normalize();
                journal.UpdatedAtUtc = DateTimeOffset.UtcNow;
                Directory.CreateDirectory(DirectoryPath);
                string json = JsonSerializer.Serialize(journal, OperationJournalJsonContext.Default.OperationJournal);
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 16 * 1024, FileOptions.SequentialScan))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }
                File.Move(temp, JournalPath(journal.Id), overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                AppPaths.Log("operation-journal-save", ex);
                return false;
            }
        }
    }

    public OperationJournal? Load(string id)
    {
        if (!IsValidId(id)) return null;
        string path = JournalPath(id);
        try
        {
            if (!File.Exists(path)) return null;
            long length = new FileInfo(path).Length;
            if (length <= 0 || length > MaxJournalBytes) return null;
            string json = File.ReadAllText(path, Encoding.UTF8);
            var journal = JsonSerializer.Deserialize(json, OperationJournalJsonContext.Default.OperationJournal);
            if (journal is null || journal.SchemaVersion != CurrentSchemaVersion) return null;
            if (!Enum.IsDefined(journal.Kind) || !Enum.IsDefined(journal.Status)) return null;
            if (journal.Items is null || journal.Items.Count == 0) return null;
            foreach (var item in journal.Items)
            {
                if (item is null || !Enum.IsDefined(item.Status)) return null;
            }
            journal.Id = id;
            journal.Normalize();
            if (journal.Items.Count == 0) return null;
            return journal;
        }
        catch (Exception ex)
        {
            AppPaths.Log("operation-journal-load", ex);
            return null;
        }
    }

    public IReadOnlyList<OperationJournal> LoadAll()
    {
        if (!Directory.Exists(DirectoryPath)) return [];
        try
        {
            // Stale atomic-write temp files can be removed safely; the committed journal file is authoritative.
            foreach (string temp in Directory.EnumerateFiles(DirectoryPath, "*.json.tmp"))
                TryDelete(temp);
        }
        catch
        {
            // Best-effort cleanup only.
        }
        var result = new List<OperationJournal>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(file);
                if (!IsValidId(id)) continue;
                var journal = Load(id);
                if (journal is not null) result.Add(journal);
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("operation-journal-load-all", ex);
        }
        result.Sort((a, b) => a.CreatedAtUtc.CompareTo(b.CreatedAtUtc));
        return result;
    }

    /// <summary>Loads journals that still need attention (in progress, failed or cancelled), cleaning up any completed leftovers.</summary>
    public IReadOnlyList<OperationJournal> LoadIncomplete()
    {
        var result = new List<OperationJournal>();
        foreach (var journal in LoadAll())
        {
            if (journal.Status == OperationJournalStatus.Completed)
            {
                CleanupTempFiles(journal, scanDestinations: true);
                Delete(journal.Id);
                continue;
            }
            result.Add(journal);
        }
        return result;
    }

    public bool Delete(string id)
    {
        if (!IsValidId(id)) return false;
        string path = JournalPath(id);
        bool deleted = false;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                deleted = true;
            }
        }
        catch (Exception ex)
        {
            AppPaths.Log("operation-journal-delete", ex);
        }
        TryDelete(path + ".tmp");
        return deleted;
    }

    public void RecordItem(OperationJournal journal, OperationJournalItem item, OperationJournalItemStatus status, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(item);
        item.Status = status;
        item.Error = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        item.CompletedAtUtc = status is OperationJournalItemStatus.Completed or OperationJournalItemStatus.Failed or OperationJournalItemStatus.Skipped
            ? DateTimeOffset.UtcNow
            : null;
        Save(journal);
    }

    public void RecordTempFile(OperationJournal journal, string path)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = SafeFullPath(path);
        if (full.Length == 0) return;
        lock (_gate)
        {
            if (journal.TempFiles.Any(t => string.Equals(t, full, StringComparison.OrdinalIgnoreCase))) return;
            journal.TempFiles.Add(full);
            Save(journal);
        }
    }

    public void RemoveTempFile(OperationJournal journal, string path)
    {
        ArgumentNullException.ThrowIfNull(journal);
        if (string.IsNullOrWhiteSpace(path)) return;
        string full = SafeFullPath(path);
        lock (_gate)
        {
            int index = journal.TempFiles.FindIndex(t => string.Equals(t, full, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return;
            journal.TempFiles.RemoveAt(index);
            Save(journal);
        }
    }

    public void SetStatus(OperationJournal journal, OperationJournalStatus status, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        journal.Status = status;
        journal.Error = string.IsNullOrWhiteSpace(error) ? null : error.Trim();
        journal.FinishedAtUtc = status is OperationJournalStatus.Completed or OperationJournalStatus.Failed or OperationJournalStatus.Cancelled
            ? DateTimeOffset.UtcNow
            : null;
        Save(journal);
    }

    /// <summary>Marks a journal finished. Completed journals are cleaned up and removed from disk.</summary>
    public void Finish(OperationJournal journal, OperationJournalStatus status, string? error = null)
    {
        ArgumentNullException.ThrowIfNull(journal);
        SetStatus(journal, status, error);
        if (status != OperationJournalStatus.Completed) return;
        CleanupTempFiles(journal, scanDestinations: true);
        Delete(journal.Id);
    }

    /// <summary>Deletes tracked <c>.part</c> temp files and optionally scans destination trees for stale copy temps.</summary>
    public int CleanupTempFiles(OperationJournal journal, bool scanDestinations = false)
    {
        ArgumentNullException.ThrowIfNull(journal);
        var errors = new List<string>();
        int removed = CleanupTempFilesCore(journal, scanDestinations, errors);
        Save(journal);
        return removed;
    }

    public OperationJournalDiscardResult Discard(string id)
    {
        var errors = new List<string>();
        if (!IsValidId(id))
            return new OperationJournalDiscardResult(false, 0, [Awaf.Core.Loc.T("无效的操作日志 ID。")]);
        var journal = Load(id);
        int removed = journal is null ? 0 : CleanupTempFilesCore(journal, scanDestinations: true, errors);
        bool deleted = Delete(id);
        return new OperationJournalDiscardResult(deleted, removed, errors);
    }

    public Task<FileOperationResult> ResumeAsync(
        OperationJournal journal,
        IProgress<FileOperationProgress>? progress = null,
        OperationPauseGate? gate = null,
        FileConflictResolver? conflictResolver = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(journal);
        return new FileOperationService().ResumeJournalAsync(journal, this, progress, gate, conflictResolver, ct);
    }

    public async Task<FileOperationResult?> ResumeAsync(
        string id,
        IProgress<FileOperationProgress>? progress = null,
        OperationPauseGate? gate = null,
        FileConflictResolver? conflictResolver = null,
        CancellationToken ct = default)
    {
        var journal = Load(id);
        if (journal is null) return null;
        return await ResumeAsync(journal, progress, gate, conflictResolver, ct).ConfigureAwait(false);
    }

    int CleanupTempFilesCore(OperationJournal journal, bool scanDestinations, List<string> errors)
    {
        int removed = 0;
        lock (_gate)
        {
            if (journal.TempFiles is { Count: > 0 })
            {
                foreach (string temp in journal.TempFiles)
                {
                    if (TryDeleteTrackedTemp(temp, errors)) removed++;
                }
                journal.TempFiles.Clear();
            }
        }
        if (!scanDestinations) return removed;
        foreach (string root in CollectScanRoots(journal))
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, TempPartPattern, s_scanOptions))
                {
                    if (TryDeleteTrackedTemp(file, errors)) removed++;
                }
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
            }
        }
        return removed;
    }

    static IEnumerable<string> CollectScanRoots(OperationJournal journal)
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path)
        {
            string value = SafeFullPath(path);
            if (value.Length == 0 || !seen.Add(value)) return;
            roots.Add(value);
        }
        Add(journal.DestinationDirectory);
        if (journal.Items is not null)
        {
            foreach (var item in journal.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Destination)) continue;
                if (item.IsDirectory) Add(item.Destination);
                else
                {
                    try { Add(Path.GetDirectoryName(item.Destination)); }
                    catch { }
                }
            }
        }
        return roots;
    }

    static bool TryDeleteTrackedTemp(string path, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (!File.Exists(path)) return false;
            try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
            File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            errors.Add(ex.Message);
            return false;
        }
    }

    static string SafeFullPath(string? path)
    {
        string value = (path ?? "").Trim();
        if (value.Length == 0) return "";
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value)); }
        catch { return value; }
    }

    static void TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
            File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup; journaling must never block file operations or shutdown.
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OperationJournal))]
internal sealed partial class OperationJournalJsonContext : JsonSerializerContext;
