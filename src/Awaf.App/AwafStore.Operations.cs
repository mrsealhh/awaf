using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// Crash-safe operation journal integration: incomplete copy/move journals are loaded on startup,
/// exposed as snapshots, and can be resumed or discarded through store APIs.
/// </summary>
public sealed partial class AwafStore
{
    readonly OperationJournalService? _operationJournals;
    bool _operationNoticeAnnounced;

    /// <summary>Incomplete journals discovered on startup (or after a refresh), oldest first.</summary>
    public State<IReadOnlyList<OperationJournal>> PendingOperationJournals { get; } = new((IReadOnlyList<OperationJournal>)Array.Empty<OperationJournal>());

    public IReadOnlyList<OperationJournal> OperationJournalSnapshots => PendingOperationJournals.Peek();

    public bool HasPendingOperationJournals => PendingOperationJournals.Peek().Count > 0;

    /// <summary>Total journal item payloads currently retained in memory for pending snapshots (diagnostics/tests).</summary>
    public int OperationJournalSnapshotItemCount
    {
        get
        {
            var snapshots = PendingOperationJournals.Peek();
            int count = 0;
            for (int i = 0; i < snapshots.Count; i++) count += snapshots[i].Items?.Count ?? 0;
            return count;
        }
    }

    /// <summary>
    /// Drops in-memory pending journal snapshots (including their item/temp-file payloads). The journal files stay on
    /// disk and are reloaded on demand by <see cref="RefreshOperationJournals"/> or by resume/discard by id.
    /// </summary>
    internal void ReleaseOperationJournalSnapshots()
    {
        if (PendingOperationJournals.Peek().Count == 0) return;
        PendingOperationJournals.Value = Array.Empty<OperationJournal>();
    }

    internal OperationJournalService? OperationJournalsForTests => _operationJournals;

    internal string? OperationJournalDirectory => _operationJournals?.DirectoryPath;

    static OperationJournalService? CreateOperationJournalService(bool persist, string? settingsPath, string? operationsDirectory)
    {
        if (!string.IsNullOrWhiteSpace(operationsDirectory))
            return new OperationJournalService(operationsDirectory);
        if (!persist) return null;
        if (!string.IsNullOrWhiteSpace(settingsPath))
        {
            string? profileDirectory = Path.GetDirectoryName(Path.GetFullPath(settingsPath));
            if (!string.IsNullOrWhiteSpace(profileDirectory))
                return new OperationJournalService(Path.Combine(profileDirectory, "ops"));
        }
        return new OperationJournalService();
    }

    void LoadPendingOperationJournals()
    {
        if (_operationJournals is null)
        {
            PendingOperationJournals.Value = Array.Empty<OperationJournal>();
            return;
        }
        PendingOperationJournals.Value = _operationJournals.LoadIncomplete();
    }

    /// <summary>Reloads incomplete journals from disk.</summary>
    public void RefreshOperationJournals() => LoadPendingOperationJournals();

    /// <summary>
    /// Resumes the pending items of a journal. Completed items are skipped and conflicts are routed through the
    /// supplied resolver (or the legacy auto-rename behaviour when no resolver is given).
    /// </summary>
    public async Task<FileOperationResult?> ResumeOperationJournalAsync(string id, FileConflictResolver? conflictResolver = null, CancellationToken ct = default)
    {
        if (_operationJournals is null || _disposed || !OperationJournalService.IsValidId(id)) return null;
        var journal = _operationJournals.Load(id);
        if (journal is null)
        {
            RefreshOperationJournals();
            return null;
        }
        var result = await _operationJournals.ResumeAsync(journal, progress: null, gate: null, conflictResolver, ct).ConfigureAwait(true);
        RefreshOperationJournals();
        return result;
    }

    /// <summary>Discards a journal and removes its leftover <c>.part</c> temporary files.</summary>
    public bool DiscardOperationJournal(string id)
    {
        if (_operationJournals is null || _disposed) return false;
        var result = _operationJournals.Discard(id);
        RefreshOperationJournals();
        return result.JournalDeleted || result.TempFilesRemoved > 0;
    }

    /// <summary>Discards every incomplete journal on disk and returns how many journal files were removed.</summary>
    public int DiscardAllOperationJournals()
    {
        if (_operationJournals is null || _disposed) return 0;
        int count = 0;
        foreach (var journal in _operationJournals.LoadIncomplete())
        {
            if (_operationJournals.Discard(journal.Id).JournalDeleted) count++;
        }
        RefreshOperationJournals();
        return count;
    }

    void AnnouncePendingOperationJournalsIfNeeded()
    {
        if (_operationNoticeAnnounced || _disposed) return;
        var pending = PendingOperationJournals.Peek();
        if (pending.Count == 0) return;
        _operationNoticeAnnounced = true;
        int remaining = pending.Sum(j => j.PendingCount);
        string firstId = pending[0].Id;
        Notify(Awaf.Core.Loc.T($"检测到 {pending.Count} 个未完成的操作（剩余 {remaining} 项），可恢复或丢弃"), NoticeKind.Warning, Awaf.Core.Loc.T("恢复"), () => _ = ResumeOperationJournalAsync(firstId));
    }
}
