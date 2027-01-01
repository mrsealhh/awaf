using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    /// <summary>File operations are sequenced by default so two destructive tasks never race on the same tree.</summary>
    public const int DefaultMaxConcurrentTasks = 1;
    public const int TaskHistoryLimit = 30;

    readonly object _queueLock = new();
    readonly List<TaskState> _taskHistory = [];
    readonly Dictionary<int, QueueEntry> _queueEntries = [];
    int _maxConcurrentTasks = DefaultMaxConcurrentTasks;
    bool _queuePausedAll;

    sealed class QueueEntry
    {
        public required TaskState Task { get; init; }
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>True while the Task Center overlay is visible.</summary>
    public State<bool> TaskCenterOpen { get; } = new(false);

    /// <summary>History rows that still retain a retryable operation body closure (diagnostics/tests).</summary>
    public int TaskHistoryPayloadCount
    {
        get { lock (_queueLock) return _taskHistory.Count(t => t.Body is not null); }
    }

    /// <summary>Releases closures retained by finished rows that can no longer be retried (completed tasks).</summary>
    internal void TrimTaskHistoryPayloads()
    {
        lock (_queueLock)
        {
            foreach (var task in _taskHistory)
            {
                if (task.Status == OperationTaskStatus.Completed) task.Body = null;
            }
        }
    }

    /// <summary>
    /// Test seam invoked after a queued task flips to Running and before its body starts. Production code
    /// leaves this null; tests use it to hold a task deterministically without large files.
    /// </summary>
    internal Func<TaskState, CancellationToken, Task>? TaskStartObserver { get; set; }

    /// <summary>Maximum number of started (running, paused or cancelling) operations. Lower values serialize work.</summary>
    public int MaxConcurrentTasks
    {
        get { lock (_queueLock) return _maxConcurrentTasks; }
        set
        {
            int clamped = Math.Max(1, value);
            bool changed;
            lock (_queueLock)
            {
                changed = _maxConcurrentTasks != clamped;
                _maxConcurrentTasks = clamped;
            }
            if (changed)
            {
                TasksVersion.Value++;
                PumpQueue();
            }
        }
    }

    /// <summary>Queued, running, paused and cancelling tasks in enqueue order (snapshot).</summary>
    public IReadOnlyList<TaskState> ActiveTasks
    {
        get { lock (_queueLock) return _tasks.ToArray(); }
    }

    /// <summary>Finished tasks (completed, failed or cancelled), newest first, bounded by <see cref="TaskHistoryLimit"/> (snapshot).</summary>
    public IReadOnlyList<TaskState> TaskHistory
    {
        get { lock (_queueLock) return _taskHistory.ToArray(); }
    }

    public int QueuedTaskCount
    {
        get { lock (_queueLock) return _tasks.Count(t => t.Status == OperationTaskStatus.Queued); }
    }

    public int RunningTaskCount
    {
        get { lock (_queueLock) return _tasks.Count(t => t.Status == OperationTaskStatus.Running); }
    }

    public int PausedTaskCount
    {
        get { lock (_queueLock) return _tasks.Count(t => t.Status == OperationTaskStatus.Paused); }
    }

    public int CancellingTaskCount
    {
        get { lock (_queueLock) return _tasks.Count(t => t.Status == OperationTaskStatus.Cancelling); }
    }

    public bool IsQueuePausedAll
    {
        get { lock (_queueLock) return _queuePausedAll; }
    }

    // ---- Queueing ---------------------------------------------------------------------------------------

    async Task EnqueueOperationAsync(
        string label,
        string detail,
        string kindLabel,
        Func<TaskState, CancellationToken, IProgress<FileOperationProgress>, Task<OperationOutcome>> body,
        bool indeterminate = true)
    {
        QueueEntry entry;
        lock (_queueLock)
        {
            if (_disposed) return;
            var task = new TaskState
            {
                Id = ++_taskSeq,
                Label = label,
                Detail = detail,
                KindLabel = kindLabel,
                Indeterminate = indeterminate,
                Status = OperationTaskStatus.Queued,
                Body = body,
                CreatedAt = DateTime.Now,
                Gate = new OperationPauseGate(),
                Cts = new CancellationTokenSource(),
            };
            entry = new QueueEntry { Task = task };
            _tasks.Add(task);
            _queueEntries[task.Id] = entry;
        }
        TasksVersion.Value++;
        PumpQueue();
        await entry.Completion.Task.ConfigureAwait(false);
        await SwitchToUiThread();
    }

    void PumpQueue()
    {
        List<QueueEntry> toStart = [];
        lock (_queueLock)
        {
            if (_disposed || _queuePausedAll) return;
            int max = Math.Max(1, _maxConcurrentTasks);
            int active = 0;
            for (int i = 0; i < _tasks.Count; i++)
            {
                var status = _tasks[i].Status;
                if (status is OperationTaskStatus.Running or OperationTaskStatus.Paused or OperationTaskStatus.Cancelling) active++;
            }
            for (int i = 0; i < _tasks.Count && active < max; i++)
            {
                var task = _tasks[i];
                if (task.Status != OperationTaskStatus.Queued) continue;
                if (!_queueEntries.TryGetValue(task.Id, out var entry)) continue;
                task.Status = OperationTaskStatus.Running;
                task.StartedAt = DateTime.Now;
                task.FinishedAt = null;
                if (string.IsNullOrWhiteSpace(task.Detail)) task.Detail = Awaf.Core.Loc.T("正在准备…");
                active++;
                toStart.Add(entry);
            }
        }
        if (toStart.Count == 0) return;
        TasksVersion.Value++;
        foreach (var entry in toStart) _ = RunEntryAsync(entry);
    }

    async Task RunEntryAsync(QueueEntry entry)
    {
        TaskState task = entry.Task;
        CancellationToken ct = task.Cts.Token;
        var progress = new Progress<FileOperationProgress>(p => UpdateTask(task, p));
        OperationOutcome outcome;
        try
        {
            if (TaskStartObserver is { } observer)
                await observer(task, ct).ConfigureAwait(false);
            var body = task.Body;
            outcome = body is null
                ? OperationOutcome.Failure(Awaf.Core.Loc.T("操作无法重试。"))
                : await body(task, ct, progress).ConfigureAwait(false) ?? OperationOutcome.Failure(Awaf.Core.Loc.T("操作未返回结果。"));
        }
        catch (OperationCanceledException)
        {
            outcome = OperationOutcome.Cancel();
        }
        catch (Exception ex)
        {
            outcome = OperationOutcome.Failure(Awaf.Core.Loc.T("操作失败：") + ex.Message, [ex.Message]);
        }
        await FinishEntryAsync(entry, outcome);
    }

    async Task FinishEntryAsync(QueueEntry entry, OperationOutcome outcome)
    {
        await SwitchToUiThread();
        TaskState task = entry.Task;
        bool changed = false;
        lock (_queueLock)
        {
            bool tracked = _tasks.Remove(task);
            if (tracked)
            {
                _queueEntries.Remove(task.Id);
                task.Status = outcome.Cancelled
                    ? OperationTaskStatus.Cancelled
                    : outcome.Succeeded ? OperationTaskStatus.Completed : OperationTaskStatus.Failed;
                task.Cancelling = false;
                task.Indeterminate = false;
                task.FinishedAt = DateTime.Now;
                task.Summary = outcome.Summary ?? "";
                task.Errors = outcome.Errors ?? [];
                task.Error = task.Errors.Count > 0 ? task.Errors[0] : "";
                if (outcome.Completed > 0) task.Completed = outcome.Completed;
                if (outcome.Total > 0) task.Total = outcome.Total;
                if (outcome.BytesDone > 0) task.BytesDone = outcome.BytesDone;
                if (outcome.BytesTotal > 0) task.BytesTotal = outcome.BytesTotal;
                if (task.Status == OperationTaskStatus.Cancelled && task.Summary.Length == 0) task.Summary = Awaf.Core.Loc.T("已取消");
                if (task.Status == OperationTaskStatus.Completed) task.Fraction = 1;
                // Completed tasks can never be retried, so release the captured operation closure immediately.
                if (task.Status == OperationTaskStatus.Completed) task.Body = null;
                if (!_disposed) AddHistoryLocked(task);
                changed = true;
            }
            try { task.Cts.Dispose(); } catch { }
        }
        entry.Completion.TrySetResult();
        if (changed)
        {
            TasksVersion.Value++;
            PumpQueue();
            bool drained;
            lock (_queueLock) drained = _tasks.Count == 0;
            if (drained) SchedulePostUseMemoryTrim();
        }
    }

    void AddHistoryLocked(TaskState task)
    {
        task.FinishedAt ??= DateTime.Now;
        _taskHistory.Insert(0, task);
        while (_taskHistory.Count > TaskHistoryLimit)
        {
            var oldest = _taskHistory[^1];
            _taskHistory.RemoveAt(_taskHistory.Count - 1);
            oldest.Body = null; // release captured parameters for evicted history rows
        }
    }

    void UpdateTask(TaskState task, FileOperationProgress progress)
    {
        bool changed = false;
        lock (_queueLock)
        {
            if (!_tasks.Contains(task)) return;
            task.Detail = string.IsNullOrEmpty(progress.CurrentName) ? $"{progress.Completed}/{progress.Total}" : progress.CurrentName;
            task.Indeterminate = false;
            task.Fraction = progress.BytesTotal > 0
                ? Math.Clamp((double)progress.BytesDone / progress.BytesTotal, 0, 1)
                : progress.Total > 0 ? Math.Clamp((double)progress.Completed / progress.Total, 0, 1) : 0;
            bool byteProgress = progress.Kind is "复制" or "移动" or "解压" or "Copy" or "Move" or "Extract";
            if (byteProgress)
            {
                task.BytesDone = progress.BytesDone;
                task.BytesTotal = progress.BytesTotal;
            }
            task.Completed = progress.Completed;
            task.Total = progress.Total;
            changed = true;
        }
        if (changed) TasksVersion.Value++;
    }

    // ---- Pause / resume / cancel / retry ----------------------------------------------------------------

    /// <summary>Pauses a running task at its next cooperative checkpoint. Queued, paused or finished tasks return false.</summary>
    public bool PauseTask(int taskId)
    {
        bool changed;
        lock (_queueLock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (task is null || task.Status != OperationTaskStatus.Running) return false;
            task.Gate.Pause();
            task.Status = OperationTaskStatus.Paused;
            task.Cancelling = false;
            changed = true;
        }
        if (changed) TasksVersion.Value++;
        return changed;
    }

    /// <summary>Resumes a paused task; disk I/O continues from the exact stream position where it stopped.</summary>
    public bool ResumeTask(int taskId)
    {
        bool changed;
        lock (_queueLock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (task is null || task.Status != OperationTaskStatus.Paused) return false;
            task.Gate.Resume();
            task.Status = OperationTaskStatus.Running;
            changed = true;
        }
        if (changed) TasksVersion.Value++;
        return changed;
    }

    /// <summary>Pauses every running task and holds queued tasks until <see cref="ResumeAll"/> is called. Returns how many running tasks were paused.</summary>
    public int PauseAll()
    {
        int paused = 0;
        bool flagChanged;
        lock (_queueLock)
        {
            if (_disposed) return 0;
            flagChanged = !_queuePausedAll;
            _queuePausedAll = true;
            foreach (var task in _tasks)
            {
                if (task.Status != OperationTaskStatus.Running) continue;
                task.Gate.Pause();
                task.Status = OperationTaskStatus.Paused;
                paused++;
            }
        }
        if (paused > 0 || flagChanged) TasksVersion.Value++;
        return paused;
    }

    /// <summary>Resumes every paused task and releases queued work held by <see cref="PauseAll"/>.</summary>
    public int ResumeAll()
    {
        int resumed = 0;
        bool flagChanged;
        lock (_queueLock)
        {
            flagChanged = _queuePausedAll;
            _queuePausedAll = false;
            foreach (var task in _tasks)
            {
                if (task.Status != OperationTaskStatus.Paused) continue;
                task.Gate.Resume();
                task.Status = OperationTaskStatus.Running;
                resumed++;
            }
        }
        if (resumed > 0 || flagChanged) TasksVersion.Value++;
        PumpQueue();
        return resumed;
    }

    /// <summary>
    /// Cancels an active or queued task. The token wakes paused checkpoints immediately; queued tasks are
    /// cancelled in place before touching the file system. Returns false when the task is not cancellable.
    /// </summary>
    public bool CancelTask(int taskId)
    {
        QueueEntry? queuedEntry = null;
        CancellationTokenSource? ctsToCancel = null;
        bool changed = false;
        lock (_queueLock)
        {
            var task = _tasks.FirstOrDefault(t => t.Id == taskId);
            if (task is null) return false;
            if (task.Status == OperationTaskStatus.Queued)
            {
                _tasks.Remove(task);
                _queueEntries.Remove(taskId, out queuedEntry);
                task.Cancelling = false;
                task.Status = OperationTaskStatus.Cancelled;
                task.Indeterminate = false;
                task.Summary = Awaf.Core.Loc.T("排队时已取消");
                task.FinishedAt = DateTime.Now;
                try { task.Cts.Dispose(); } catch { }
                if (!_disposed) AddHistoryLocked(task);
                changed = true;
            }
            else if (task.Status is OperationTaskStatus.Running or OperationTaskStatus.Paused)
            {
                task.Cancelling = true;
                task.Status = OperationTaskStatus.Cancelling;
                ctsToCancel = task.Cts;
                changed = true;
            }
        }
        if (ctsToCancel is not null)
        {
            try { ctsToCancel.Cancel(); } catch (ObjectDisposedException) { } catch { }
        }
        if (queuedEntry is not null)
            queuedEntry.Completion.TrySetResult();
        if (changed) TasksVersion.Value++;
        if (queuedEntry is not null)
        {
            PumpQueue();
            bool drained;
            lock (_queueLock) drained = _tasks.Count == 0;
            if (drained) SchedulePostUseMemoryTrim();
        }
        return changed;
    }

    /// <summary>
    /// Re-enqueues a failed or cancelled task from history with the same parameters and a fresh pause gate/token.
    /// Returns false when the id is not retryable or is already queued/running (duplicate retries are rejected).
    /// </summary>
    public bool RetryTask(int id)
    {
        bool retried = false;
        lock (_queueLock)
        {
            if (_disposed) return false;
            int index = _taskHistory.FindIndex(t => t.Id == id);
            if (index < 0) return false;
            var task = _taskHistory[index];
            if (!task.CanRetry || task.Body is null) return false;
            if (_tasks.Any(t => t.Id == id) || _queueEntries.ContainsKey(id)) return false;
            _taskHistory.RemoveAt(index);
            task.Status = OperationTaskStatus.Queued;
            task.Cancelling = false;
            task.Indeterminate = true;
            task.Fraction = 0;
            task.Detail = Awaf.Core.Loc.T("等待重试…");
            task.BytesDone = 0;
            task.BytesTotal = 0;
            task.Completed = 0;
            task.Total = 0;
            task.Summary = "";
            task.Error = "";
            task.Errors = [];
            task.RetryCount++;
            task.StartedAt = null;
            task.FinishedAt = null;
            task.Cts = new CancellationTokenSource();
            task.Gate = new OperationPauseGate();
            _tasks.Add(task);
            _queueEntries[id] = new QueueEntry { Task = task };
            retried = true;
        }
        if (retried)
        {
            TasksVersion.Value++;
            PumpQueue();
        }
        return retried;
    }

    /// <summary>Retries every retryable failed/cancelled history entry in chronological order. Returns how many were enqueued.</summary>
    public Task<int> RetryFailedAsync()
    {
        int[] ids;
        lock (_queueLock)
        {
            if (_disposed) return Task.FromResult(0);
            ids = _taskHistory.Where(t => t.CanRetry && t.Body is not null).Select(t => t.Id).Reverse().ToArray();
        }
        int count = 0;
        foreach (int id in ids)
            if (RetryTask(id)) count++;
        return Task.FromResult(count);
    }

    /// <summary>Clears completed, failed and cancelled history rows. Active and queued tasks are untouched.</summary>
    public int ClearFinishedTasks()
    {
        int removed;
        lock (_queueLock)
        {
            removed = _taskHistory.Count;
            foreach (var task in _taskHistory) task.Body = null;
            _taskHistory.Clear();
        }
        if (removed > 0)
        {
            TasksVersion.Value++;
            SchedulePostUseMemoryTrim();
        }
        return removed;
    }

    // ---- Task Center overlay ----------------------------------------------------------------------------

    public void OpenTaskCenter()
    {
        if (_disposed) return;
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        CommandOpen.Value = false;
        QuickLookOpen.Value = false;
        HistoryOpen.Value = false;
        CloseContextMenu();
        CloseTabMenu();
        TaskCenterOpen.Value = true;
        TasksVersion.Value++;
    }

    public void CloseTaskCenter()
    {
        if (!TaskCenterOpen.Peek()) return;
        TaskCenterOpen.Value = false;
        FocusListSoon();
        SchedulePostUseMemoryTrim();
    }

    public void ToggleTaskCenter()
    {
        if (TaskCenterOpen.Peek()) CloseTaskCenter();
        else OpenTaskCenter();
    }

    // ---- Store disposal ---------------------------------------------------------------------------------

    void DisposeQueue()
    {
        var completions = new List<TaskCompletionSource>();
        var running = new List<(CancellationTokenSource Cts, OperationPauseGate Gate)>();
        lock (_queueLock)
        {
            foreach (var task in _tasks)
            {
                if (task.Status == OperationTaskStatus.Queued)
                {
                    if (_queueEntries.Remove(task.Id, out var entry)) completions.Add(entry.Completion);
                    try { task.Cts.Dispose(); } catch { }
                }
                else
                {
                    running.Add((task.Cts, task.Gate));
                }
            }
            _queueEntries.Clear();
            _tasks.Clear();
            foreach (var task in _taskHistory) task.Body = null;
            _taskHistory.Clear();
            _queuePausedAll = false;
        }
        foreach (var completion in completions) completion.TrySetResult();
        foreach (var (cts, gate) in running)
        {
            try { cts.Cancel(); } catch { }
            try { gate.Resume(); } catch { }
        }
        TasksVersion.Value++;
    }
}
