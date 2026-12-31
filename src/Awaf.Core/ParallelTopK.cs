using System.Buffers;

namespace Awaf.Core;

/// <summary>
/// Parallel chunked top-K scanning. The index range [0, count) is divided into contiguous chunks
/// (default 32K entries); every chunk scans in ascending index order into a private
/// <see cref="TopKCollector{TCandidate}"/> and the per-chunk sorted outputs are merged in ascending
/// chunk order into one final collector. The result is identical to <see cref="SequentialTopK"/>
/// for the same comparer, including comparer ties (earlier index wins).
/// </summary>
/// <remarks>
/// Allocation behavior: <see cref="Scan{TCandidate}(int,int,IComparer{TCandidate},TopKScanner{TCandidate},int,CancellationToken)"/>
/// allocates the delegate/closure supplied by the caller once per call, a small array of chunk
/// collectors, pooled K-sized entry buffers per chunk, and the final result array (at most K items).
/// The per-candidate scan path allocates nothing.
/// </remarks>
public static class ParallelTopK
{
    public const int DefaultChunkSize = 32768;

    public static TopKResult<TCandidate> Scan<TCandidate>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TopKScanner<TCandidate> scanner,
        int chunkSize = DefaultChunkSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        ArgumentNullException.ThrowIfNull(scanner);
        return ScanCore<TCandidate, DelegateScanner<TCandidate>>(
            count, topK, comparer, new DelegateScanner<TCandidate>(scanner), chunkSize, cancellationToken);
    }

    public static TopKResult<TCandidate> Scan<TCandidate, TScanner>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TScanner scanner,
        int chunkSize = DefaultChunkSize,
        CancellationToken cancellationToken = default)
        where TScanner : struct, ITopKScanner<TCandidate>
    {
        ArgumentNullException.ThrowIfNull(comparer);
        return ScanCore<TCandidate, TScanner>(count, topK, comparer, scanner, chunkSize, cancellationToken);
    }

    static TopKResult<TCandidate> ScanCore<TCandidate, TScanner>(
        int count,
        int topK,
        IComparer<TCandidate> comparer,
        TScanner scanner,
        int chunkSize,
        CancellationToken cancellationToken)
        where TScanner : struct, ITopKScanner<TCandidate>
    {
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        cancellationToken.ThrowIfCancellationRequested();
        if (count <= 0 || topK <= 0)
            return new TopKResult<TCandidate>([], 0);

        int chunkCount = (count + chunkSize - 1) / chunkSize;
        var parts = new TopKCollector<TCandidate>?[chunkCount];
        var matchedCounts = new long[chunkCount];
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        try
        {
            try
            {
                Parallel.For(0, chunkCount, options, chunkIndex =>
                {
                    int start = chunkIndex * chunkSize;
                    int end = Math.Min(start + chunkSize, count);
                    var local = new TopKCollector<TCandidate>(topK, comparer);
                    try
                    {
                        long localMatched = 0;
                        for (int i = start; i < end; i++)
                        {
                            if ((i & 1023) == 0) cancellationToken.ThrowIfCancellationRequested();
                            if (scanner.TryGet(i, out TCandidate candidate))
                            {
                                localMatched++;
                                local.Consider(in candidate);
                            }
                        }
                        matchedCounts[chunkIndex] = localMatched;
                        parts[chunkIndex] = local;
                    }
                    catch
                    {
                        local.Dispose();
                        throw;
                    }
                });
            }
            catch (AggregateException ex) when (ParallelCancelHelper.IsCancellationOnly(ex))
            {
                throw new OperationCanceledException("The parallel top-K scan was canceled.", ex, cancellationToken);
            }

            using var merged = new TopKCollector<TCandidate>(topK, comparer);
            long totalMatched = 0;
            TCandidate[]? buffer = null;
            try
            {
                buffer = ArrayPool<TCandidate>.Shared.Rent(topK);
                for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
                {
                    TopKCollector<TCandidate> part = parts[chunkIndex]!;
                    int partCount = part.Count;
                    totalMatched += matchedCounts[chunkIndex];
                    if (partCount == 0) continue;
                    int copied = part.DrainSortedTo(buffer.AsSpan(0, partCount));
                    for (int i = 0; i < copied; i++)
                    {
                        TCandidate candidate = buffer[i];
                        merged.Consider(in candidate);
                    }
                }
                return new TopKResult<TCandidate>(merged.ToArraySorted(), totalMatched);
            }
            finally
            {
                if (buffer is not null)
                {
                    Array.Clear(buffer, 0, Math.Min(topK, buffer.Length));
                    ArrayPool<TCandidate>.Shared.Return(buffer);
                }
            }
        }
        finally
        {
            for (int i = 0; i < parts.Length; i++)
                parts[i]?.Dispose();
        }
    }
}

/// <summary>
/// Parallel range-chunk helper for custom scans that do not use top-K collection.
/// The callback receives half-open ranges [start, end) in arbitrary thread order; it must be
/// thread-safe. Cancellation is observed before and between chunks and by Parallel.For itself.
/// </summary>
public static class ParallelRanges
{
    public static void ForEachChunk(
        int count,
        int chunkSize,
        Action<int, int> body,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        cancellationToken.ThrowIfCancellationRequested();
        if (count <= 0) return;

        int chunkCount = (count + chunkSize - 1) / chunkSize;
        var options = new ParallelOptions { CancellationToken = cancellationToken };
        try
        {
            Parallel.For(0, chunkCount, options, chunkIndex =>
            {
                int start = chunkIndex * chunkSize;
                int end = Math.Min(start + chunkSize, count);
                cancellationToken.ThrowIfCancellationRequested();
                body(start, end);
            });
        }
        catch (AggregateException ex) when (ParallelCancelHelper.IsCancellationOnly(ex))
        {
            throw new OperationCanceledException("The parallel range scan was canceled.", ex, cancellationToken);
        }
    }
}

static class ParallelCancelHelper
{
    public static bool IsCancellationOnly(AggregateException exception)
    {
        var inner = exception.InnerExceptions;
        if (inner.Count == 0) return false;
        for (int i = 0; i < inner.Count; i++)
            if (inner[i] is not OperationCanceledException) return false;
        return true;
    }
}
