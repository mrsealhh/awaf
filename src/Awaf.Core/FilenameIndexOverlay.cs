namespace Awaf.Core;

/// <summary>
/// Small, immutable overlay of FileId-journal deltas applied on top of an immutable <see cref="FilenameIndex"/>.
/// USN monitor changes are O(delta) dictionary/set updates instead of copying and re-indexing millions of entries;
/// search scans the base snapshot skipping overridden/removed keys and appends matching overlay upserts.
/// </summary>
public sealed class FilenameIndexOverlay
{
    public static readonly FilenameIndexOverlay Empty = new([], []);

    readonly Dictionary<IndexEntryKey, IndexEntry> _upserts;
    readonly HashSet<IndexEntryKey> _removed;

    FilenameIndexOverlay(Dictionary<IndexEntryKey, IndexEntry> upserts, HashSet<IndexEntryKey> removed)
    {
        _upserts = upserts;
        _removed = removed;
    }

    internal sealed class KeyComparer : IEqualityComparer<IndexEntryKey>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(IndexEntryKey x, IndexEntryKey y) =>
            string.Equals(x.RelativeFolder ?? "", y.RelativeFolder ?? "", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(x.Name ?? "", y.Name ?? "", StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(IndexEntryKey obj) => HashCode.Combine(
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.RelativeFolder ?? ""),
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name ?? ""));
    }

    internal Dictionary<IndexEntryKey, IndexEntry> Upserts => _upserts;
    internal HashSet<IndexEntryKey> Removed => _removed;

    public int Count => _upserts.Count + _removed.Count;
    public bool IsEmpty => _upserts.Count == 0 && _removed.Count == 0;

    /// <summary>True when a base-index entry must be skipped (removed or superseded by an overlay upsert).</summary>
    public bool OverridesBase(string relativeFolder, string name)
    {
        if (IsEmpty) return false;
        var key = new IndexEntryKey(relativeFolder ?? "", name ?? "");
        return _removed.Contains(key) || _upserts.ContainsKey(key);
    }

    /// <summary>Applies a USN delta on top of this overlay, returning a new immutable overlay.</summary>
    public FilenameIndexOverlay Apply(FilenameIndexDelta? delta)
    {
        if (delta is null || (delta.Removals.Count == 0 && delta.Upserts.Count == 0)) return this;
        var upserts = new Dictionary<IndexEntryKey, IndexEntry>(_upserts, KeyComparer.Instance);
        var removed = new HashSet<IndexEntryKey>(_removed, KeyComparer.Instance);
        foreach (IndexEntryKey key in delta.Removals)
        {
            var normalized = new IndexEntryKey(key.RelativeFolder ?? "", key.Name ?? "");
            upserts.Remove(normalized);
            removed.Add(normalized);
        }
        foreach (IndexEntry entry in delta.Upserts)
        {
            var key = new IndexEntryKey(entry.RelativeFolder ?? "", entry.Name);
            removed.Remove(key);
            upserts[key] = entry;
        }
        return new FilenameIndexOverlay(upserts, removed);
    }

    /// <summary>Materializes the overlay as a single delta suitable for <see cref="FilenameIndex.ApplyDelta"/>.</summary>
    public FilenameIndexDelta ToDelta()
    {
        var delta = new FilenameIndexDelta();
        foreach (IndexEntryKey key in _removed) delta.Removals.Add(key);
        foreach (IndexEntry entry in _upserts.Values) delta.Upserts.Add(entry);
        return delta;
    }
}
