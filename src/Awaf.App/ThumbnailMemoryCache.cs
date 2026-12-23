using System.Diagnostics.CodeAnalysis;
using Awaf.Core;

namespace Awaf.App;

/// <summary>
/// Least-recently-used cache bounded by both entry count and estimated bytes. A hit moves the entry to the
/// most-recent end; inserts evict from the least-recent end until both budgets fit. A single item larger than
/// the whole byte budget is skipped (never cached), so an oversized image cannot flush or exceed the cache.
/// Not thread-safe: callers serialize access (AwafStore guards thumbnail caches with its memory gate).
/// </summary>
internal sealed class ThumbnailMemoryCache<TKey, TValue> where TKey : notnull
{
    sealed class Entry(TKey key, TValue value, long bytes)
    {
        public TKey Key { get; } = key;
        public TValue Value { get; } = value;
        public long Bytes { get; } = bytes;
    }

    readonly Dictionary<TKey, LinkedListNode<Entry>> _entries;
    readonly LinkedList<Entry> _lru = new();
    int _maxEntries;
    long _maxBytes;

    public ThumbnailMemoryCache(int maxEntries, long maxBytes, IEqualityComparer<TKey>? comparer = null)
    {
        ValidateBudget(maxEntries, maxBytes);
        _maxEntries = maxEntries;
        _maxBytes = maxBytes;
        _entries = new Dictionary<TKey, LinkedListNode<Entry>>(comparer);
    }

    public int MaxEntries => _maxEntries;
    public long MaxBytes => _maxBytes;
    public int Count => _entries.Count;
    public long Bytes { get; private set; }

    /// <summary>
    /// Updates the entry/byte limits for a memory profile change and immediately evicts least-recently-used entries
    /// until the cache fits the new bounds (raising a limit never drops cached entries).
    /// </summary>
    public void SetBudget(int maxEntries, long maxBytes)
    {
        ValidateBudget(maxEntries, maxBytes);
        _maxEntries = maxEntries;
        _maxBytes = maxBytes;
        while ((_entries.Count > _maxEntries || Bytes > _maxBytes) && _lru.Last is { } tail)
            RemoveNode(tail);
    }

    static void ValidateBudget(int maxEntries, long maxBytes)
    {
        if (maxEntries < 1) throw new ArgumentOutOfRangeException(nameof(maxEntries));
        if (maxBytes < 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
    }

    public bool ContainsKey(TKey key) => _entries.ContainsKey(key);

    /// <summary>Looks up a value and marks it as the most-recently used entry.</summary>
    public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_entries.TryGetValue(key, out var node))
        {
            Touch(node);
            value = node.Value.Value;
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>
    /// Inserts or replaces an entry, then evicts least-recently-used entries until both limits fit.
    /// Returns false without touching the cache when the item alone exceeds the byte budget.
    /// </summary>
    public bool Add(TKey key, TValue value, long byteSize)
    {
        if (byteSize < 0) byteSize = 0;
        if (byteSize > _maxBytes) return false;
        if (_entries.TryGetValue(key, out var existing))
            RemoveNode(existing);
        var node = new LinkedListNode<Entry>(new Entry(key, value, byteSize));
        _lru.AddFirst(node);
        _entries[key] = node;
        Bytes += byteSize;
        while (_entries.Count > _maxEntries || Bytes > _maxBytes)
        {
            var tail = _lru.Last;
            if (tail is null) break;
            RemoveNode(tail);
        }
        return true;
    }

    public bool TryRemove(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        if (_entries.TryGetValue(key, out var node))
        {
            value = node.Value.Value;
            RemoveNode(node);
            return true;
        }
        value = default;
        return false;
    }

    public bool Remove(TKey key)
    {
        if (!_entries.TryGetValue(key, out var node)) return false;
        RemoveNode(node);
        return true;
    }

    public void Clear()
    {
        _entries.Clear();
        _lru.Clear();
        Bytes = 0;
    }

    void Touch(LinkedListNode<Entry> node)
    {
        if (ReferenceEquals(_lru.First, node)) return;
        _lru.Remove(node);
        _lru.AddFirst(node);
    }

    void RemoveNode(LinkedListNode<Entry> node)
    {
        _lru.Remove(node);
        _entries.Remove(node.Value.Key);
        Bytes -= node.Value.Bytes;
        if (Bytes < 0) Bytes = 0;
    }
}

/// <summary>Estimates decoded image memory from pixel dimensions, falling back to a multiple of raw bytes.</summary>
internal static class ThumbnailMemoryEstimator
{
    public static long EstimateDecodedBytes(byte[] bytes)
    {
        if (bytes.Length == 0) return 0;
        if (ImageDimensions.TryRead(bytes, out int width, out int height) && width > 0 && height > 0)
        {
            long pixels = (long)width * height;
            if (pixels > long.MaxValue / 4) return long.MaxValue;
            return Math.Max(1, pixels * 4);
        }
        // Unknown dimensions: assume four decoded bytes per encoded byte as a conservative fallback.
        return Math.Max(1, (long)bytes.Length * 4);
    }
}
