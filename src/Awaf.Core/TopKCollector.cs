using System.Buffers;

namespace Awaf.Core;

/// <summary>
/// Random-access candidate scanner used by <see cref="SequentialTopK"/> and
/// <see cref="ParallelTopK{T}"/>. Returns true and sets <paramref name="candidate"/> when the entry
/// at <paramref name="index"/> matches the query, false otherwise.
/// </summary>
public delegate bool TopKScanner<TCandidate>(int index, out TCandidate candidate);

/// <summary>
/// Struct-friendly scanner interface alternative to <see cref="TopKScanner{TCandidate}"/>. A struct
/// implementation avoids allocating a closure when the caller's scan state is stored in fields.
/// </summary>
public interface ITopKScanner<TCandidate>
{
    bool TryGet(int index, out TCandidate candidate);
}

/// <summary>
/// Result of a bounded top-K scan. <see cref="Items"/> is sorted best-first according to the
/// caller's comparer (earlier-scanned candidates win comparer ties).
/// </summary>
public readonly struct TopKResult<TCandidate>
{
    public TopKResult(TCandidate[] items, long matchedCount)
    {
        Items = items;
        MatchedCount = matchedCount;
    }

    /// <summary>Sorted best-first candidates, at most K entries.</summary>
    public TCandidate[] Items { get; }

    /// <summary>Total number of candidates for which the scanner returned true.</summary>
    public long MatchedCount { get; }

    public int Count => Items.Length;
}

/// <summary>
/// Bounded top-K collector backed by a min-heap of pooled entries. The heap root is the worst
/// retained candidate. Comparer ties are broken deterministically in favor of the candidate
/// offered first, so a sequential scan and a merged parallel scan produce identical results.
/// </summary>
/// <remarks>
/// <see cref="Consider"/> never allocates. Construction rents one pooled array of at most
/// <c>capacity</c> entries; <see cref="Dispose"/> returns it. This type is not thread-safe; use one
/// collector per thread/partition and merge the sorted outputs deterministically.
/// </remarks>
public sealed class TopKCollector<TCandidate> : IDisposable
{
    readonly struct Entry
    {
        public Entry(TCandidate candidate, long sequence)
        {
            Candidate = candidate;
            Sequence = sequence;
        }

        public TCandidate Candidate { get; }
        public long Sequence { get; }
    }

    sealed class EntryComparer : IComparer<Entry>
    {
        readonly IComparer<TCandidate> _comparer;

        public EntryComparer(IComparer<TCandidate> comparer) => _comparer = comparer;

        public int Compare(Entry x, Entry y)
        {
            int c = _comparer.Compare(x.Candidate, y.Candidate);
            return c != 0 ? c : x.Sequence.CompareTo(y.Sequence);
        }
    }

    readonly IComparer<TCandidate> _comparer;
    readonly EntryComparer _entryComparer;
    readonly int _capacity;
    Entry[]? _heap;
    int _count;
    long _nextSequence;

    public TopKCollector(int capacity, IComparer<TCandidate> comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _comparer = comparer;
        _entryComparer = new EntryComparer(comparer);
        _capacity = capacity;
        _heap = capacity > 0 ? ArrayPool<Entry>.Shared.Rent(capacity) : [];
    }

    public int Capacity => _capacity;

    public int Count => _count;

    /// <summary>
    /// Offers a candidate to the collector. Returns true when it was inserted into the retained
    /// set. When full, a candidate is accepted only if strictly better than the current worst;
    /// equal candidates are rejected so earlier offers retain their position.
    /// </summary>
    public bool Consider(in TCandidate candidate)
    {
        Entry[]? heap = _heap ?? throw new ObjectDisposedException(nameof(TopKCollector<TCandidate>));
        if (_capacity == 0) return false;

        if (_count < _capacity)
        {
            int index = _count;
            heap[index] = new Entry(candidate, _nextSequence++);
            SiftUp(heap, index);
            _count = index + 1;
            return true;
        }

        Entry root = heap[0];
        int againstRoot = _comparer.Compare(candidate, root.Candidate);
        if (againstRoot > 0 || (againstRoot == 0 && _nextSequence >= root.Sequence))
            return false;

        heap[0] = new Entry(candidate, _nextSequence++);
        SiftDown(heap, 0, _count);
        return true;
    }

    public void Clear()
    {
        if (_heap is not null && _count > 0)
            Array.Clear(_heap, 0, _count);
        _count = 0;
        _nextSequence = 0;
    }

    /// <summary>
    /// Copies retained candidates to <paramref name="destination"/> sorted best-first with ties in
    /// offer order. Does not modify the collector. Returns the number copied.
    /// </summary>
    public int CopySortedTo(Span<TCandidate> destination)
    {
        Entry[]? heap = _heap ?? throw new ObjectDisposedException(nameof(TopKCollector<TCandidate>));
        int count = _count;
        if (destination.Length < count)
            throw new ArgumentException("Destination is smaller than the number of retained candidates.", nameof(destination));
        if (count == 0) return 0;

        Entry[] temp = ArrayPool<Entry>.Shared.Rent(count);
        try
        {
            Array.Copy(heap, temp, count);
            Array.Sort(temp, 0, count, _entryComparer);
            for (int i = 0; i < count; i++) destination[i] = temp[i].Candidate;
            return count;
        }
        finally
        {
            Array.Clear(temp, 0, count);
            ArrayPool<Entry>.Shared.Return(temp);
        }
    }

    /// <summary>Returns retained candidates sorted best-first (new array of length Count).</summary>
    public TCandidate[] ToArraySorted()
    {
        int count = _count;
        if (count == 0) return [];
        var items = new TCandidate[count];
        CopySortedTo(items);
        return items;
    }

    /// <summary>
    /// Removes and copies all retained candidates sorted best-first into
    /// <paramref name="destination"/>, leaving the collector empty. Used to merge partitions
    /// without an intermediate array. Returns the number copied.
    /// </summary>
    public int DrainSortedTo(Span<TCandidate> destination)
    {
        Entry[]? heap = _heap ?? throw new ObjectDisposedException(nameof(TopKCollector<TCandidate>));
        int count = _count;
        if (destination.Length < count)
            throw new ArgumentException("Destination is smaller than the number of retained candidates.", nameof(destination));
        for (int i = count - 1; i >= 0; i--)
        {
            destination[i] = heap[0].Candidate;
            RemoveRoot(heap);
        }
        _nextSequence = 0;
        return count;
    }

    public void Dispose()
    {
        Entry[]? heap = _heap;
        if (heap is null) return;
        _heap = null;
        if (_count > 0) Array.Clear(heap, 0, _count);
        _count = 0;
        if (_capacity > 0) ArrayPool<Entry>.Shared.Return(heap);
    }

    // Note: capacity 0 keeps a non-null empty heap so Consider can be called safely
    // (it returns false); Dispose nulls the heap to detect use-after-dispose.

    void RemoveRoot(Entry[] heap)
    {
        int last = _count - 1;
        Entry moved = heap[last];
        heap[last] = default;
        _count = last;
        if (last > 0)
        {
            heap[0] = moved;
            SiftDown(heap, 0, last);
        }
    }

    void SiftUp(Entry[] heap, int index)
    {
        Entry item = heap[index];
        while (index > 0)
        {
            int parent = (index - 1) >> 1;
            Entry parentItem = heap[parent];
            if (CompareEntries(in item, in parentItem) <= 0) break;
            heap[index] = parentItem;
            index = parent;
        }
        heap[index] = item;
    }

    void SiftDown(Entry[] heap, int index, int count)
    {
        Entry item = heap[index];
        while (true)
        {
            int left = (index << 1) + 1;
            if (left >= count) break;
            int right = left + 1;
            int worstChild = left;
            if (right < count && CompareEntries(in heap[right], in heap[left]) > 0)
                worstChild = right;
            if (CompareEntries(in heap[worstChild], in item) <= 0) break;
            heap[index] = heap[worstChild];
            index = worstChild;
        }
        heap[index] = item;
    }

    int CompareEntries(in Entry left, in Entry right)
    {
        int c = _comparer.Compare(left.Candidate, right.Candidate);
        return c != 0 ? c : left.Sequence.CompareTo(right.Sequence);
    }
}

/// <summary>Single-threaded reference top-K scan over [0, count).</summary>
public static class SequentialTopK
{
    public static TopKResult<TCandidate> Scan<TCandidate>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TopKScanner<TCandidate> scanner,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        ArgumentNullException.ThrowIfNull(scanner);
        return ScanCore<TCandidate, DelegateScanner<TCandidate>>(
            count, topK, comparer, new DelegateScanner<TCandidate>(scanner), cancellationToken);
    }

    public static TopKResult<TCandidate> Scan<TCandidate, TScanner>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TScanner scanner,
        CancellationToken cancellationToken = default)
        where TScanner : struct, ITopKScanner<TCandidate>
    {
        ArgumentNullException.ThrowIfNull(comparer);
        return ScanCore<TCandidate, TScanner>(count, topK, comparer, scanner, cancellationToken);
    }

    static TopKResult<TCandidate> ScanCore<TCandidate, TScanner>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TScanner scanner,
        CancellationToken cancellationToken)
        where TScanner : struct, ITopKScanner<TCandidate>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (count <= 0 || topK <= 0)
            return new TopKResult<TCandidate>([], 0);

        using var collector = new TopKCollector<TCandidate>(topK, comparer);
        long matched = 0;
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (scanner.TryGet(i, out TCandidate candidate))
            {
                matched++;
                collector.Consider(in candidate);
            }
        }
        return new TopKResult<TCandidate>(collector.ToArraySorted(), matched);
    }
}

readonly struct DelegateScanner<TCandidate> : ITopKScanner<TCandidate>
{
    readonly TopKScanner<TCandidate> _scanner;

    public DelegateScanner(TopKScanner<TCandidate> scanner) => _scanner = scanner;

    public bool TryGet(int index, out TCandidate candidate) => _scanner(index, out candidate);
}
