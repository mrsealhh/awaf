namespace Awaf.Core;

/// <summary>Result of looking up a real folder in the bounded listing cache.</summary>
public enum ListingCacheStatus
{
    /// <summary>No reusable entry exists for the folder and hidden-file mode.</summary>
    Miss,
    /// <summary>Entry is within its freshness TTL and not marked dirty.</summary>
    Fresh,
    /// <summary>Entry is usable for stale-while-revalidate: expired TTL or marked dirty by a watcher/mutation.</summary>
    Stale,
}

/// <summary>Immutable snapshot of a cached directory listing plus its cache metadata.</summary>
public sealed class ListingCacheEntry
{
    internal ListingCacheEntry(string path, DirectoryListing listing, bool showHidden, DateTime loadedAt, long estimatedBytes, DateTime cachedAt)
    {
        Path = path;
        Listing = listing;
        ShowHidden = showHidden;
        LoadedAt = loadedAt;
        EstimatedBytes = estimatedBytes;
        CachedAt = cachedAt;
    }

    public string Path { get; }
    public DirectoryListing Listing { get; }
    public bool ShowHidden { get; }
    public DateTime LoadedAt { get; }
    public long EstimatedBytes { get; }
    public DateTime CachedAt { get; internal set; }
    public bool Dirty { get; internal set; }
}

/// <summary>Lookup outcome for <see cref="ListingCache.Lookup"/>.</summary>
public readonly record struct ListingCacheLookup(ListingCacheStatus Status, ListingCacheEntry? Entry)
{
    public static ListingCacheLookup Miss => new(ListingCacheStatus.Miss, null);
    public bool Found => Status != ListingCacheStatus.Miss;
    public bool Fresh => Status == ListingCacheStatus.Fresh;
    public bool Stale => Status == ListingCacheStatus.Stale;
}

/// <summary>
/// Small bounded in-memory cache of real-folder listings keyed by normalized folder path.
/// Recent folders are retained for instant tab/back-forward switches; entries expire by TTL or are marked
/// dirty by file-watcher/mutation invalidation and can then be shown stale while revalidated in the background.
/// Not thread-affine: every operation is guarded by a lock because FileSystemWatcher callbacks run off the UI thread.
/// </summary>
public sealed class ListingCache
{
    public const int DefaultMaxEntries = 16;
    public const long DefaultMaxBytes = 8L * 1024 * 1024;
    public static readonly TimeSpan DefaultTtl = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultMaxStaleAge = TimeSpan.FromMinutes(5);

    sealed class Entry
    {
        public Entry(string key, ListingCacheEntry value)
        {
            Key = key;
            Value = value;
        }

        public string Key { get; }
        public ListingCacheEntry Value { get; }
        public LinkedListNode<Entry>? Node { get; set; }
    }

    readonly object _gate = new();
    readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    readonly LinkedList<Entry> _lru = new();
    readonly Func<DateTime> _clock;
    readonly int _maxEntries;
    readonly long _maxBytes;
    readonly TimeSpan _ttl;
    readonly TimeSpan _maxStaleAge;
    long _estimatedBytes;
    long _freshHits;
    long _staleHits;
    long _misses;
    long _evictions;

    public ListingCache(
        int maxEntries = DefaultMaxEntries,
        long maxBytes = DefaultMaxBytes,
        TimeSpan? ttl = null,
        TimeSpan? maxStaleAge = null,
        Func<DateTime>? clock = null)
    {
        if (maxEntries <= 0) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _maxEntries = maxEntries;
        _maxBytes = maxBytes;
        _ttl = ttl ?? DefaultTtl;
        if (_ttl < TimeSpan.Zero) _ttl = TimeSpan.Zero;
        _maxStaleAge = maxStaleAge ?? DefaultMaxStaleAge;
        if (_maxStaleAge < _ttl) _maxStaleAge = _ttl;
        _clock = clock ?? (() => DateTime.UtcNow);
    }

    public int MaxEntries => _maxEntries;
    public long MaxBytes => _maxBytes;
    public TimeSpan Ttl => _ttl;
    public TimeSpan MaxStaleAge => _maxStaleAge;

    public int Count { get { lock (_gate) return _entries.Count; } }
    public long EstimatedBytes { get { lock (_gate) return _estimatedBytes; } }
    public long FreshHits { get { lock (_gate) return _freshHits; } }
    public long StaleHits { get { lock (_gate) return _staleHits; } }
    public long Misses { get { lock (_gate) return _misses; } }
    public long Evictions { get { lock (_gate) return _evictions; } }

    /// <summary>Normalizes a real folder path to the cache key (full path, trailing separator trimmed).</summary>
    public static string NormalizeKey(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        return PathUtil.TryNormalize(path, null, out string normalized, out _) ? normalized : path.Trim();
    }

    public ListingCacheLookup Lookup(string path, bool showHidden = false)
    {
        string key = NormalizeKey(path);
        if (key.Length == 0)
        {
            lock (_gate) _misses++;
            return ListingCacheLookup.Miss;
        }
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                _misses++;
                return ListingCacheLookup.Miss;
            }
            if (entry.Value.ShowHidden != showHidden)
            {
                // Hidden entries were filtered differently, so the cached rows are not interchangeable.
                RemoveEntry(entry);
                _misses++;
                return ListingCacheLookup.Miss;
            }
            DateTime now = _clock();
            TimeSpan age = now - entry.Value.CachedAt;
            if (age < TimeSpan.Zero) age = TimeSpan.Zero;
            if (age > _maxStaleAge)
            {
                RemoveEntry(entry);
                _misses++;
                return ListingCacheLookup.Miss;
            }
            MoveToFront(entry);
            bool fresh = !entry.Value.Dirty && age <= _ttl;
            if (fresh) _freshHits++; else _staleHits++;
            return new ListingCacheLookup(fresh ? ListingCacheStatus.Fresh : ListingCacheStatus.Stale, entry.Value);
        }
    }

    public bool TryGet(string path, bool showHidden, out ListingCacheEntry? entry, out bool fresh)
    {
        var lookup = Lookup(path, showHidden);
        entry = lookup.Entry;
        fresh = lookup.Fresh;
        return lookup.Found;
    }

    /// <summary>Stores a successful listing, replacing any older entry for the same normalized path.</summary>
    public void Put(string path, DirectoryListing listing, bool showHidden, DateTime loadedAt)
    {
        ArgumentNullException.ThrowIfNull(listing);
        if (!listing.Success) return;
        string key = NormalizeKey(string.IsNullOrWhiteSpace(listing.Path) ? path : listing.Path);
        if (key.Length == 0) return;
        long bytes = EstimateBytes(listing);
        lock (_gate)
        {
            if (bytes > _maxBytes)
            {
                if (_entries.TryGetValue(key, out Entry? oversized)) RemoveEntry(oversized);
                return;
            }
            DateTime now = _clock();
            if (_entries.TryGetValue(key, out Entry? existing))
            {
                RemoveEntry(existing);
            }
            var value = new ListingCacheEntry(key, listing, showHidden, loadedAt, bytes, now);
            var entry = new Entry(key, value);
            entry.Node = new LinkedListNode<Entry>(entry);
            _lru.AddFirst(entry.Node);
            _entries[key] = entry;
            _estimatedBytes += bytes;
            while (_entries.Count > _maxEntries || _estimatedBytes > _maxBytes)
            {
                LinkedListNode<Entry>? last = _lru.Last;
                if (last is null) break;
                RemoveEntry(last.Value);
                _evictions++;
            }
        }
    }

    /// <summary>Removes one exact folder entry (refresh/mutation of that folder).</summary>
    public bool Invalidate(string path)
    {
        string key = NormalizeKey(path);
        if (key.Length == 0) return false;
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out Entry? entry)) return false;
            RemoveEntry(entry);
            return true;
        }
    }

    /// <summary>Removes the folder and every cached descendant (directory delete/rename/move).</summary>
    public int InvalidateSubtree(string path)
    {
        string key = NormalizeKey(path);
        if (key.Length == 0) return 0;
        string prefix = key.EndsWith(Path.DirectorySeparatorChar) ? key : key + Path.DirectorySeparatorChar;
        lock (_gate)
        {
            var remove = new List<Entry>();
            foreach (var pair in _entries)
            {
                if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase) ||
                    pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    remove.Add(pair.Value);
            }
            foreach (Entry entry in remove) RemoveEntry(entry);
            return remove.Count;
        }
    }

    /// <summary>Marks an entry as needing silent revalidation on the next lookup (watcher event).</summary>
    public bool MarkDirty(string path)
    {
        string key = NormalizeKey(path);
        if (key.Length == 0) return false;
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out Entry? entry)) return false;
            entry.Value.Dirty = true;
            return true;
        }
    }

    /// <summary>Clears all cached listings (dispose/TrimMemory).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lru.Clear();
            _estimatedBytes = 0;
        }
    }

    public void ResetStatistics()
    {
        lock (_gate)
        {
            _freshHits = 0;
            _staleHits = 0;
            _misses = 0;
            _evictions = 0;
        }
    }

    void MoveToFront(Entry entry)
    {
        if (entry.Node is null) return;
        if (entry.Node.List?.First == entry.Node) return;
        _lru.Remove(entry.Node);
        _lru.AddFirst(entry.Node);
    }

    void RemoveEntry(Entry entry)
    {
        _entries.Remove(entry.Key);
        if (entry.Node is not null) _lru.Remove(entry.Node);
        _estimatedBytes -= entry.Value.EstimatedBytes;
        if (_estimatedBytes < 0) _estimatedBytes = 0;
    }

    /// <summary>Rough retained-size estimate for a listing (entry objects, reference arrays and string payloads).</summary>
    public static long EstimateBytes(DirectoryListing listing)
    {
        ArgumentNullException.ThrowIfNull(listing);
        long bytes = 256;
        bytes += StringBytes(listing.Path);
        bytes += StringBytes(listing.Error);
        bytes += (long)listing.AllEntries.Count * 8;
        bytes += (long)listing.Entries.Count * 8;
        for (int i = 0; i < listing.AllEntries.Count; i++)
        {
            FileEntry entry = listing.AllEntries[i];
            bytes += 176; // FileEntry object header + fields
            bytes += StringBytes(entry.Path);
            bytes += StringBytes(entry.Name);
            bytes += StringBytes(entry.Extension);
            bytes += StringBytes(entry.LinkTarget);
        }
        return bytes;
    }

    static long StringBytes(string? value) => value is null ? 0 : 32 + (long)value.Length * 2;
}
