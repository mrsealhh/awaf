using System.Text.Json.Serialization;

namespace Awaf.Core;

/// <summary>Kind of file operation tracked by an <see cref="OperationJournal"/>.</summary>
public enum OperationJournalKind
{
    Copy,
    Move,
}

/// <summary>Lifecycle state of a journaled file operation.</summary>
public enum OperationJournalStatus
{
    InProgress,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>Per top-level item state inside an operation journal.</summary>
public enum OperationJournalItemStatus
{
    Pending,
    Completed,
    Failed,
    Skipped,
}

/// <summary>One top-level source/destination pair of a journaled copy or move batch.</summary>
public sealed class OperationJournalItem
{
    public string Source { get; set; } = "";
    public string Destination { get; set; } = "";
    public bool IsDirectory { get; set; }
    public bool Overwrite { get; set; }
    public OperationJournalItemStatus Status { get; set; } = OperationJournalItemStatus.Pending;
    public long Size { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }

    public OperationJournalItem Clone() => new()
    {
        Source = Source,
        Destination = Destination,
        IsDirectory = IsDirectory,
        Overwrite = Overwrite,
        Status = Status,
        Size = Size,
        Error = Error,
        CompletedAtUtc = CompletedAtUtc,
    };
}

/// <summary>
/// Crash-safe metadata for a copy or move batch. The journal is persisted atomically after every
/// top-level item so an interrupted operation can be resumed or discarded on the next startup.
/// </summary>
public sealed class OperationJournal
{
    public int SchemaVersion { get; set; } = OperationJournalService.CurrentSchemaVersion;
    public string Id { get; set; } = "";
    public OperationJournalKind Kind { get; set; }
    public string DestinationDirectory { get; set; } = "";
    public OperationJournalStatus Status { get; set; } = OperationJournalStatus.InProgress;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public long TotalBytes { get; set; }
    public int Skipped { get; set; }
    public string? Error { get; set; }
    public List<OperationJournalItem> Items { get; set; } = [];
    public List<string> TempFiles { get; set; } = [];

    [JsonIgnore]
    public int PendingCount => Items.Count(i => i.Status == OperationJournalItemStatus.Pending);

    [JsonIgnore]
    public int CompletedCount => Items.Count(i => i.Status == OperationJournalItemStatus.Completed);

    [JsonIgnore]
    public bool IsIncomplete => Status != OperationJournalStatus.Completed;

    public void Normalize()
    {
        if (SchemaVersion <= 0) SchemaVersion = OperationJournalService.CurrentSchemaVersion;
        Id = (Id ?? "").Trim();
        DestinationDirectory = NormalizePath(DestinationDirectory);
        if (CreatedAtUtc == default) CreatedAtUtc = DateTimeOffset.UtcNow;
        if (UpdatedAtUtc == default) UpdatedAtUtc = CreatedAtUtc;
        if (FinishedAtUtc == default) FinishedAtUtc = null;
        if (TotalBytes < 0) TotalBytes = 0;
        var items = new List<OperationJournalItem>();
        if (Items is not null)
        {
            foreach (var item in Items)
            {
                if (item is null) continue;
                item.Source = NormalizePath(item.Source);
                item.Destination = NormalizePath(item.Destination);
                if (item.Source.Length == 0 && item.Destination.Length == 0) continue;
                if (item.Size < 0) item.Size = 0;
                if (!Enum.IsDefined(item.Status)) item.Status = OperationJournalItemStatus.Pending;
                if (item.CompletedAtUtc == default) item.CompletedAtUtc = null;
                item.Error = string.IsNullOrWhiteSpace(item.Error) ? null : item.Error.Trim();
                items.Add(item);
                if (items.Count >= OperationJournalService.MaxItems) break;
            }
        }
        Items = items;
        var temps = new List<string>();
        if (TempFiles is not null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string? temp in TempFiles)
            {
                string value = NormalizePath(temp);
                if (value.Length == 0 || !seen.Add(value)) continue;
                temps.Add(value);
            }
        }
        TempFiles = temps;
        Skipped = Items.Count(i => i.Status == OperationJournalItemStatus.Skipped);
        Error = string.IsNullOrWhiteSpace(Error) ? null : Error.Trim();
        if (!Enum.IsDefined(Kind)) Kind = OperationJournalKind.Copy;
        if (!Enum.IsDefined(Status)) Status = OperationJournalStatus.InProgress;
    }

    public OperationJournal Clone()
    {
        var copy = new OperationJournal
        {
            SchemaVersion = SchemaVersion,
            Id = Id,
            Kind = Kind,
            DestinationDirectory = DestinationDirectory,
            Status = Status,
            CreatedAtUtc = CreatedAtUtc,
            UpdatedAtUtc = UpdatedAtUtc,
            FinishedAtUtc = FinishedAtUtc,
            TotalBytes = TotalBytes,
            Skipped = Skipped,
            Error = Error,
            Items = Items is null ? [] : Items.Select(i => i.Clone()).ToList(),
            TempFiles = TempFiles is null ? [] : [.. TempFiles],
        };
        return copy;
    }

    static string NormalizePath(string? path)
    {
        string value = (path ?? "").Trim();
        if (value.Length == 0) return "";
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value)); }
        catch { return value; }
    }
}

/// <summary>Result of discarding an incomplete journal and cleaning up its leftover temporary files.</summary>
public sealed record OperationJournalDiscardResult(
    bool JournalDeleted,
    int TempFilesRemoved,
    IReadOnlyList<string> Errors);
