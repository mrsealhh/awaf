using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public enum ViewMode { Details, Icons, List, Photos, Columns }
public enum NoticeKind { Info, Success, Warning, Error }
public enum DialogKind { Prompt, Confirm, Properties, Shortcuts, About, Update, Conflict }

public enum UpdatePhase { Idle, Checking, UpToDate, Available, Downloading, Ready, Failed }

public sealed record UpdateSnapshot(
    UpdatePhase Phase,
    ReleaseInfo? Latest,
    double Progress,
    long BytesReceived,
    long BytesTotal,
    string Message,
    DateTime? CheckedAt = null,
    string? DownloadPath = null,
    string? ExpectedSha256 = null,
    string? Error = null);

public sealed record NoticeState(int Id, string Text, NoticeKind Kind, string? ActionLabel = null, Action? Action = null);

public sealed record DialogState(
    DialogKind Kind,
    string Title,
    string Message = "",
    string ConfirmLabel = "",
    bool Danger = false,
    string InitialValue = "",
    string? Placeholder = null,
    Func<string, Task>? OnConfirm = null,
    string? PropertyPath = null,
    bool IsFolder = false,
    string? PropertyName = null,
    FileEntry? PropertyEntry = null,
    string? PropertyArchivePath = null,
    RecycleEntry? PropertyRecycleEntry = null,
    FileConflictInfo? Conflict = null);

public enum ContextMenuScope { Entry, Background, Place }

public sealed record ContextMenuState(
    double X,
    double Y,
    FileEntry? Entry,
    IReadOnlyList<FileEntry> Targets,
    bool OnEmpty,
    string? PlacePath = null,
    ContextMenuScope Scope = ContextMenuScope.Entry,
    PaneSide Pane = PaneSide.Primary)
{
    public bool IsPlace => Scope == ContextMenuScope.Place && !string.IsNullOrEmpty(PlacePath);
}

public sealed record TabMenuState(int TabIndex, double X, double Y);

/// <summary>Coarse category of a file operation shown as an icon/label in the operation history.</summary>
public enum OperationKind { Other, NewFolder, NewFile, Rename, BatchRename, Copy, Move, RecycleDelete, Extract, Compress, Shortcut }

/// <summary>Where an undoable operation currently sits: applied on the undo stack, or undone on the redo stack.</summary>
public enum HistoryEntryState { Undoable, Redoable, Undone, Applied }

/// <summary>Immutable snapshot row of the operation history timeline (newest first from the store).</summary>
public sealed record OperationHistoryEntry(
    int Id,
    string Label,
    string Detail,
    OperationKind Kind,
    DateTime Timestamp,
    HistoryEntryState State,
    bool CanRedo);

/// <summary>
/// An undoable operation. <see cref="Undo"/> reverts it; the optional <see cref="Redo"/> re-applies it
/// after a successful undo. Entries without a redo delegate are undone once and not offered for redo.
/// </summary>
public sealed record UndoEntry(string Label, Func<Task> Undo)
{
    public string Detail { get; init; } = "";
    public OperationKind Kind { get; init; } = OperationKind.Other;
    public Func<Task>? Redo { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public int Id { get; internal set; }
    public HistoryEntryState State { get; internal set; } = HistoryEntryState.Undoable;
    public bool CanRedo => Redo is not null;
}

public sealed record ListingState(
    string Path,
    IReadOnlyList<FileEntry> AllEntries,
    IReadOnlyList<FileEntry> Entries,
    int HiddenCount,
    bool Loading,
    string? Error,
    TimeSpan Elapsed,
    DateTime LoadedAt)
{
    public static ListingState Empty(string path) => new(path, [], [], 0, false, null, TimeSpan.Zero, DateTime.MinValue);
    public bool Success => Error is null;
}

public sealed record PreviewTargetState(PreviewData? Data, bool Loading, string Path = "");

/// <summary>One directory pane in Miller-style Columns view (column-1, column-2, ...).</summary>
public sealed record ColumnPane(
    string Path,
    IReadOnlyList<FileEntry> Entries,
    bool Loading,
    string? Error,
    int TotalCount = 0,
    bool Truncated = false)
{
    public bool Success => Error is null && !Loading;
    public bool IsEmpty => !Loading && Error is null && Entries.Count == 0;
}

/// <summary>Transient child columns displayed to the right of the current folder column.</summary>
public sealed record ColumnsState(IReadOnlyList<ColumnPane> Panes, bool AtCap = false)
{
    public static ColumnsState Empty { get; } = new([], false);
    public int ColumnCount => Panes.Count + 1;
    public bool IsEmpty => Panes.Count == 0 && !AtCap;
}

public sealed class SearchState
{
    public required string Root { get; init; }
    public required string Query { get; init; }
    public bool Running { get; set; }
    public SearchOutcome? Outcome { get; set; }
    public CancellationTokenSource Cts { get; init; } = new();
    // Transient index build progress reported while the search runs (UI thread writes).
    public bool BuildingIndex { get; set; }
    public int IndexedEntries { get; set; }
    public int IndexedDirectories { get; set; }
    public string ProgressFolder { get; set; } = "";
}

/// <summary>Lifecycle of a queued file operation shown in the status bar, Task Center and history.</summary>
public enum OperationTaskStatus { Queued, Running, Paused, Cancelling, Completed, Failed, Cancelled }

/// <summary>Result summary returned by a queued operation body to the queue coordinator.</summary>
public sealed record OperationOutcome(
    bool Succeeded,
    bool Cancelled,
    string Summary,
    IReadOnlyList<string> Errors,
    int Completed = 0,
    int Total = 0,
    long BytesDone = 0,
    long BytesTotal = 0)
{
    public static OperationOutcome Success(string summary = "", int Completed = 0, int Total = 0, long BytesDone = 0, long BytesTotal = 0) =>
        new(true, false, summary, [], Completed, Total, BytesDone, BytesTotal);
    public static OperationOutcome Failure(string summary, IReadOnlyList<string>? errors = null, int Completed = 0, int Total = 0, long BytesDone = 0, long BytesTotal = 0) =>
        new(false, false, summary, errors ?? (summary.Length > 0 ? [summary] : []), Completed, Total, BytesDone, BytesTotal);
    public static OperationOutcome Cancel(string? summary = null) => new(false, true, summary ?? Awaf.Core.Loc.T("已取消"), []);
}

public sealed class TaskState
{
    public int Id { get; init; }
    public required string Label { get; set; }
    public string Detail { get; set; } = "";
    public string KindLabel { get; init; } = "";
    public double Fraction { get; set; }
    public bool Indeterminate { get; set; }
    public bool Cancelling { get; set; }
    public OperationTaskStatus Status { get; set; } = OperationTaskStatus.Queued;
    public CancellationTokenSource Cts { get; set; } = new();
    public OperationPauseGate Gate { get; set; } = new();
    public DateTime CreatedAt { get; init; } = DateTime.Now;
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public long BytesDone { get; set; }
    public long BytesTotal { get; set; }
    public int Completed { get; set; }
    public int Total { get; set; }
    public int RetryCount { get; set; }
    public string Summary { get; set; } = "";
    public string Error { get; set; } = "";
    public IReadOnlyList<string> Errors { get; set; } = [];

    public bool IsFinished => Status is OperationTaskStatus.Completed or OperationTaskStatus.Failed or OperationTaskStatus.Cancelled;
    public bool IsActive => Status is OperationTaskStatus.Running or OperationTaskStatus.Paused or OperationTaskStatus.Cancelling;
    public bool CanPause => Status == OperationTaskStatus.Running;
    public bool CanResume => Status == OperationTaskStatus.Paused;
    public bool CanRetry => Status is OperationTaskStatus.Failed or OperationTaskStatus.Cancelled;

    public TimeSpan Duration =>
        StartedAt is { } start && FinishedAt is { } end && end >= start ? end - start : TimeSpan.Zero;

    internal Func<TaskState, CancellationToken, IProgress<FileOperationProgress>, Task<OperationOutcome>>? Body { get; set; }
}

public sealed class WorkspaceTab
{
    public NavigationHistory History { get; }
    public bool Pinned { get; set; }
    public string? CustomTitle { get; set; }

    public WorkspaceTab(string location, bool pinned = false, string? customTitle = null)
    {
        History = new NavigationHistory(location);
        Pinned = pinned;
        CustomTitle = customTitle;
    }

    public string Location => History.Current;
    public bool IsHome => Locations.IsHome(Location);
    public bool IsRecycle => Locations.IsRecycle(Location);
    public string Title => !string.IsNullOrWhiteSpace(CustomTitle) ? CustomTitle! : IsRecycle ? Awaf.Core.Loc.T("回收站") : PathUtil.GetDisplayName(Location);
    public string PathHint => IsHome ? Awaf.Core.Loc.T("快速访问、最近位置与驱动器") : IsRecycle ? Awaf.Core.Loc.T("回收站 · 可还原到原位置") : Location;
    public string IconKey => IsHome ? "home" : IsRecycle ? "trash" : ShellPlaces.IconKeyForPath(Location);
}

public sealed record PaletteItem(
    string Id,
    string Title,
    string Subtitle,
    string IconKey,
    string Category,
    string Shortcut,
    Action Run,
    string Keywords = "");

public sealed record ClipboardState(IReadOnlyList<string> Paths, bool Cut)
{
    public int Count => Paths.Count;
    public string Label => Cut ? Awaf.Core.Loc.T($"已剪切 {Count} 项") : Awaf.Core.Loc.T($"已复制 {Count} 项");
}

public sealed record HashState(string? Value, bool Computing, string? Error = null);

public sealed record ShortcutInfo(string Keys, string Description);
