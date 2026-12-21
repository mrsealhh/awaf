using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public enum ViewMode { Details, Icons, List, Photos, Columns }
public enum NoticeKind { Info, Success, Warning, Error }
public enum DialogKind { Prompt, Confirm, Properties, Shortcuts, About, Update }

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
    string ConfirmLabel = "确定",
    bool Danger = false,
    string InitialValue = "",
    string? Placeholder = null,
    Func<string, Task>? OnConfirm = null,
    string? PropertyPath = null,
    bool IsFolder = false,
    string? PropertyName = null);

public sealed record ContextMenuState(double X, double Y, FileEntry? Entry, IReadOnlyList<FileEntry> Targets, bool OnEmpty);

public sealed record TabMenuState(int TabIndex, double X, double Y);

public sealed record UndoEntry(string Label, Func<Task> Undo);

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

public sealed class TaskState
{
    public int Id { get; init; }
    public required string Label { get; set; }
    public string Detail { get; set; } = "";
    public double Fraction { get; set; }
    public bool Indeterminate { get; set; }
    public bool Cancelling { get; set; }
    public CancellationTokenSource Cts { get; init; } = new();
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
    public string Title => !string.IsNullOrWhiteSpace(CustomTitle) ? CustomTitle! : PathUtil.GetDisplayName(Location);
    public string PathHint => IsHome ? "快速访问、最近位置与驱动器" : Location;
    public string IconKey => IsHome ? "home" : ShellPlaces.IconKeyForPath(Location);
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
    public string Label => Cut ? $"已剪切 {Count} 项" : $"已复制 {Count} 项";
}

public sealed record HashState(string? Value, bool Computing, string? Error = null);

public sealed record ShortcutInfo(string Keys, string Description);
