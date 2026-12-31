using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// In-memory matching over compact columnar <see cref="FilenameIndex"/> snapshots (mapped typed columns + distinct
/// UTF-8 name pool), plus optional small overlay upserts. Results are the globally best <c>maxResults</c> matches.
/// </summary>
internal static unsafe class SearchIndexEngine
{
    const int CancellationCheckMask = 0x3FF;
    const int HiddenFlags = 2 | 4 | 16;
    const int MaxCachedFolders = 8192;

    // Tunable thresholds exposed to tests; production defaults favor parallel scans for large indexes.
    internal static int ParallelNameThreshold = 65536;
    internal static int ParallelEntryThreshold = 500000;
    internal static bool TwoPhaseCollection = true;

    readonly struct BaseCandidate
    {
        public readonly byte* NamePtr;
        public readonly int Index;
        public readonly int NameLength;
        public readonly int FolderDepth;
        readonly uint _metaScore;

        public BaseCandidate(int index, int score, byte* namePtr, int nameLength, uint meta, int folderDepth)
        {
            NamePtr = namePtr;
            Index = index;
            NameLength = nameLength;
            FolderDepth = folderDepth;
            _metaScore = meta | ((uint)score << 30);
        }

        public int Score => (int)(_metaScore >> 30);
        public uint Meta => _metaScore & 0x3FFFFFFFu;
        public uint FolderId => Meta & IndexV3Format.MetaFolderMask;
        public byte Flags => (byte)((Meta >> IndexV3Format.MetaFlagsShift) & IndexV3Format.MetaFlagsMask);
        public FileKind Kind => (FileKind)((Meta >> IndexV3Format.MetaKindShift) & IndexV3Format.MetaKindMask);
        public ReadOnlySpan<byte> NameUtf8 => new(NamePtr, NameLength);
    }

    /// <summary>
    /// Total-order ranking over base candidates. The keys mirror <see cref="FileSearchService.SortHits"/>
    /// (score, folder depth, natural name, folder ignore-case, name ordinal, size, modified, created, kind)
    /// and end with the entry index so the order is deterministic and matches a sequential scan with
    /// offer-order tie-breaking.
    /// </summary>
    sealed class BaseCandidateComparer : IComparer<BaseCandidate>
    {
        readonly IndexEntryView _view;

        public BaseCandidateComparer(in IndexEntryView view) => _view = view;

        int IComparer<BaseCandidate>.Compare(BaseCandidate x, BaseCandidate y) => Compare(in x, in y);

        public int Compare(in BaseCandidate x, in BaseCandidate y)
        {
            if (x.Index == y.Index) return 0;
            int c = x.Score.CompareTo(y.Score);
            if (c != 0) return c;
            c = x.FolderDepth.CompareTo(y.FolderDepth);
            if (c != 0) return c;

            bool sameName = x.NamePtr == y.NamePtr && x.NameLength == y.NameLength;
            if (!sameName)
            {
                ReadOnlySpan<byte> nameX = new(x.NamePtr, x.NameLength);
                ReadOnlySpan<byte> nameY = new(y.NamePtr, y.NameLength);
                if (!TryCompareNaturalUtf8(nameX, nameY, out c))
                    c = CompareNaturalFallback(nameX, nameY);
                if (c != 0) return c;
            }

            uint folderXId = x.FolderId;
            uint folderYId = y.FolderId;
            if (folderXId != folderYId)
            {
                ReadOnlySpan<byte> folderX = FastFolderUtf8(in _view, folderXId);
                ReadOnlySpan<byte> folderY = FastFolderUtf8(in _view, folderYId);
                if (!TryCompareOrdinalIgnoreCaseUtf8(folderX, folderY, out c))
                    c = CompareFolderFallback(folderX, folderY);
                if (c != 0) return c;
            }
            if (!sameName)
            {
                ReadOnlySpan<byte> nameX = new(x.NamePtr, x.NameLength);
                ReadOnlySpan<byte> nameY = new(y.NamePtr, y.NameLength);
                if (!TryCompareOrdinalUtf8(nameX, nameY, out c))
                    c = CompareNameOrdinalFallback(nameX, nameY);
                if (c != 0) return c;
            }
            c = _view.Size(x.Index).CompareTo(_view.Size(y.Index));
            if (c != 0) return c;
            c = _view.ModifiedTicks(x.Index).CompareTo(_view.ModifiedTicks(y.Index));
            if (c != 0) return c;
            c = _view.CreatedTicks(x.Index).CompareTo(_view.CreatedTicks(y.Index));
            if (c != 0) return c;
            c = ((int)x.Kind).CompareTo((int)y.Kind);
            if (c != 0) return c;
            return x.Index.CompareTo(y.Index);
        }
    }

    sealed class BestFirstComparer : IComparer<SearchHit>
    {
        public static readonly BestFirstComparer Instance = new();

        public int Compare(SearchHit? x, SearchHit? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return 1;
            if (y is null) return -1;
            int c = x.Score.CompareTo(y.Score);
            if (c != 0) return c;
            c = Depth(x.RelativeFolder).CompareTo(Depth(y.RelativeFolder));
            if (c != 0) return c;
            c = NaturalStringComparer.Instance.Compare(x.Entry.Name, y.Entry.Name);
            if (c != 0) return c;
            c = string.Compare(x.RelativeFolder, y.RelativeFolder, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = string.Compare(x.Entry.Name, y.Entry.Name, StringComparison.Ordinal);
            if (c != 0) return c;
            c = x.Entry.Size.CompareTo(y.Entry.Size);
            if (c != 0) return c;
            c = x.Entry.Modified.Ticks.CompareTo(y.Entry.Modified.Ticks);
            if (c != 0) return c;
            c = x.Entry.Created.Ticks.CompareTo(y.Entry.Created.Ticks);
            if (c != 0) return c;
            return ((int)x.Entry.Kind).CompareTo((int)y.Entry.Kind);
        }

        static int Depth(string relativeFolder)
        {
            if (relativeFolder.Length == 0) return 0;
            int depth = 1;
            for (int i = 0; i < relativeFolder.Length; i++)
                if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
            return depth;
        }
    }

    sealed class WorstFirstComparer : IComparer<SearchHit>
    {
        public static readonly WorstFirstComparer Instance = new();
        public int Compare(SearchHit? x, SearchHit? y) => -BestFirstComparer.Instance.Compare(x, y);
    }

    /// <summary>
    /// Bounded min-heap holding the best <see cref="Capacity"/> candidates. Root is the worst retained
    /// candidate. The comparer is a total order, so no sequence tie-break is required.
    /// </summary>
    struct CandidateHeap
    {
        public BaseCandidate[] Items;
        public int Count;
        public readonly int Capacity;

        public CandidateHeap(BaseCandidate[] items, int capacity)
        {
            Items = items;
            Capacity = capacity;
            Count = 0;
        }

        public void Consider(in BaseCandidate candidate, BaseCandidateComparer comparer)
        {
            int count = Count;
            if (count < Capacity)
            {
                Items[count] = candidate;
                count++;
                Count = count;
                if (count == Capacity) BuildHeap(comparer);
                return;
            }
            if (Capacity == 0) return;

            BaseCandidate root = Items[0];
            if (candidate.Score > root.Score) return;
            if (candidate.Score == root.Score && comparer.Compare(in candidate, in root) >= 0) return;
            SiftDown(Items, 0, count, in candidate, comparer);
        }

        void BuildHeap(BaseCandidateComparer comparer)
        {
            BaseCandidate[] items = Items;
            int count = Count;
            for (int i = (count >> 1) - 1; i >= 0; i--)
            {
                BaseCandidate item = items[i];
                SiftDown(items, i, count, in item, comparer);
            }
        }

        static void SiftDown(BaseCandidate[] items, int index, int count, in BaseCandidate item, BaseCandidateComparer comparer)
        {
            while (true)
            {
                int left = (index << 1) + 1;
                if (left >= count) break;
                int right = left + 1;
                int worst = left;
                if (right < count && comparer.Compare(in items[right], in items[left]) > 0) worst = right;
                BaseCandidate worstItem = items[worst];
                if (comparer.Compare(in worstItem, in item) <= 0) break;
                items[index] = worstItem;
                index = worst;
            }
            items[index] = item;
        }
    }

    /// <summary>Prepared single/multi-term matcher avoiding per-name term folding and UTF-8 decoding.</summary>
    readonly struct NameQueryMatcher
    {
        const int ModeGeneric = 0;
        const int ModeAsciiSingle = 1;
        const int ModeCaselessUtf8Single = 2;

        readonly string[] _terms;
        readonly int _termCount;
        readonly int _mode;
        readonly string _singleTerm;
        readonly byte[]? _prepared;

        public NameQueryMatcher(string[] terms)
        {
            _terms = terms;
            _termCount = terms.Length;
            _mode = ModeGeneric;
            _singleTerm = "";
            _prepared = null;
            if (_termCount != 1) return;

            string term = terms[0];
            _singleTerm = term;
            if (term.Length == 0)
            {
                _mode = ModeAsciiSingle;
                _prepared = [];
                return;
            }

            bool ascii = true;
            for (int i = 0; i < term.Length; i++)
            {
                if (term[i] >= 0x80) { ascii = false; break; }
            }
            if (ascii)
            {
                byte[] folded = new byte[term.Length];
                for (int i = 0; i < term.Length; i++)
                {
                    byte b = (byte)term[i];
                    folded[i] = (uint)(b - (byte)'A') <= (uint)('Z' - 'A') ? (byte)(b + 32) : b;
                }
                _prepared = folded;
                _mode = ModeAsciiSingle;
                return;
            }

            // A term whose characters are unchanged by invariant upper/lower casing matches with
            // plain ordinal UTF-8 byte comparison (valid UTF-8 is self-synchronizing).
            bool caseless = true;
            for (int i = 0; i < term.Length; i++)
            {
                char ch = term[i];
                if (ch >= 0xD800 && ch <= 0xDFFF) { caseless = false; break; }
                if (char.ToUpperInvariant(ch) != ch || char.ToLowerInvariant(ch) != ch) { caseless = false; break; }
            }
            if (caseless)
            {
                _prepared = Encoding.UTF8.GetBytes(term);
                _mode = ModeCaselessUtf8Single;
            }
        }

        public unsafe int Score(byte* namePtr, int length, int availableBytes)
        {
            ReadOnlySpan<byte> nameUtf8 = new(namePtr, length);
            int mode = _mode;
            if (mode == ModeAsciiSingle)
                return ScoreSingleAscii(namePtr, length, availableBytes, _prepared!, _singleTerm);
            if (mode == ModeCaselessUtf8Single)
                return ScoreSingleCaselessUtf8(nameUtf8, _prepared!);
            if (_termCount == 1)
                return NameMatcher.ScoreSingleUtf8(nameUtf8, _singleTerm.AsSpan());
            return NameMatcher.ScoreMultipleUtf8(nameUtf8, _terms.AsSpan());
        }

        static uint LowerBitsMask(int count) => count >= 32 ? uint.MaxValue : (1u << count) - 1;

        static unsafe int ScoreSingleAscii(byte* namePtr, int length, int availableBytes, ReadOnlySpan<byte> foldedTerm, string originalTerm)
        {
            ReadOnlySpan<byte> name = new(namePtr, length);
            int termLength = foldedTerm.Length;
            if (termLength == 0) return length == 0 ? 0 : 1;
            if (termLength > length) return -1;
            int found = IndexOfAsciiIgnoreCase(namePtr, length, availableBytes, name, foldedTerm);
            if (found == -2) return NameMatcher.ScoreSingleUtf8(name, originalTerm.AsSpan());
            if (found < 0) return -1;
            if (found != 0) return 2;
            return length == termLength ? 0 : 1;
        }

        // Returns -2 when the name contains non-ASCII bytes and must use the general UTF-16 matcher.
        static unsafe int IndexOfAsciiIgnoreCase(byte* namePtr, int length, int availableBytes, ReadOnlySpan<byte> name, ReadOnlySpan<byte> foldedTerm)
        {
            byte first = foldedTerm[0];
            int termLength = foldedTerm.Length;
            int limit = length - termLength;
            byte firstUpper = (uint)(first - (byte)'a') <= (uint)('z' - 'a') ? (byte)(first - 32) : first;
            if (Vector256.IsHardwareAccelerated && length >= 16 && availableBytes >= 32)
            {
                Vector256<byte> firstLowerVector = Vector256.Create(first);
                Vector256<byte> firstUpperVector = Vector256.Create(firstUpper);
                Vector256<byte> highBitVector = Vector256.Create((byte)0x80);
                if (length <= 32)
                {
                    Vector256<byte> value = MemoryMarshal.Read<Vector256<byte>>(new ReadOnlySpan<byte>(namePtr, 32));
                    uint highBits = Vector256.BitwiseAnd(value, highBitVector).ExtractMostSignificantBits();
                    if ((highBits & LowerBitsMask(length)) != 0) return -2;
                    Vector256<byte> matches = Vector256.BitwiseOr(
                        Vector256.Equals(value, firstLowerVector),
                        Vector256.Equals(value, firstUpperVector));
                    uint bits = matches.ExtractMostSignificantBits() & LowerBitsMask(limit + 1);
                    while (bits != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(bits);
                        int verified = VerifyCandidate(name, bit, foldedTerm);
                        if (verified >= 0) return verified;
                        if (verified == -2) return -2;
                        bits &= bits - 1;
                    }
                    return -1;
                }
                int pos = 0;
                for (; pos + 32 <= length; pos += 32)
                {
                    Vector256<byte> value = MemoryMarshal.Read<Vector256<byte>>(new ReadOnlySpan<byte>(namePtr + pos, 32));
                    if ((value & highBitVector) != Vector256<byte>.Zero) return -2;
                    Vector256<byte> matches = Vector256.BitwiseOr(
                        Vector256.Equals(value, firstLowerVector),
                        Vector256.Equals(value, firstUpperVector));
                    uint bits = matches.ExtractMostSignificantBits();
                    while (bits != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(bits);
                        int candidate = pos + bit;
                        if (candidate <= limit)
                        {
                            int verified = VerifyCandidate(name, candidate, foldedTerm);
                            if (verified >= 0) return verified;
                            if (verified == -2) return -2;
                        }
                        bits &= bits - 1;
                    }
                }
                if (pos < length)
                {
                    int tailStart = length - 32;
                    Vector256<byte> value = MemoryMarshal.Read<Vector256<byte>>(new ReadOnlySpan<byte>(namePtr + tailStart, 32));
                    if ((value & highBitVector) != Vector256<byte>.Zero) return -2;
                    Vector256<byte> matches = Vector256.BitwiseOr(
                        Vector256.Equals(value, firstLowerVector),
                        Vector256.Equals(value, firstUpperVector));
                    uint bits = matches.ExtractMostSignificantBits();
                    while (bits != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(bits);
                        int candidate = tailStart + bit;
                        if (candidate >= pos && candidate <= limit)
                        {
                            int verified = VerifyCandidate(name, candidate, foldedTerm);
                            if (verified >= 0) return verified;
                            if (verified == -2) return -2;
                        }
                        bits &= bits - 1;
                    }
                }
                return -1;
            }
            if (Vector128.IsHardwareAccelerated && length >= 16)
            {
                Vector128<byte> firstLowerVector = Vector128.Create(first);
                Vector128<byte> firstUpperVector = Vector128.Create(firstUpper);
                Vector128<byte> highBit = Vector128.Create((byte)0x80);
                int pos = 0;
                for (; pos + 16 <= length; pos += 16)
                {
                    Vector128<byte> value = MemoryMarshal.Read<Vector128<byte>>(name.Slice(pos, 16));
                    if ((value & highBit) != Vector128<byte>.Zero) return -2;
                    Vector128<byte> matches = Vector128.BitwiseOr(
                        Vector128.Equals(value, firstLowerVector),
                        Vector128.Equals(value, firstUpperVector));
                    uint bits = matches.ExtractMostSignificantBits();
                    while (bits != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(bits);
                        int candidate = pos + bit;
                        if (candidate <= limit)
                        {
                            int verified = VerifyCandidate(name, candidate, foldedTerm);
                            if (verified >= 0) return verified;
                            if (verified == -2) return -2;
                        }
                        bits &= bits - 1;
                    }
                }
                if (pos < length)
                {
                    // Overlapping final vector covers the tail without a scalar loop.
                    int tailStart = length - 16;
                    Vector128<byte> value = MemoryMarshal.Read<Vector128<byte>>(name.Slice(tailStart, 16));
                    if ((value & highBit) != Vector128<byte>.Zero) return -2;
                    Vector128<byte> matches = Vector128.BitwiseOr(
                        Vector128.Equals(value, firstLowerVector),
                        Vector128.Equals(value, firstUpperVector));
                    uint bits = matches.ExtractMostSignificantBits();
                    while (bits != 0)
                    {
                        int bit = BitOperations.TrailingZeroCount(bits);
                        int candidate = tailStart + bit;
                        if (candidate >= pos && candidate <= limit)
                        {
                            int verified = VerifyCandidate(name, candidate, foldedTerm);
                            if (verified >= 0) return verified;
                            if (verified == -2) return -2;
                        }
                        bits &= bits - 1;
                    }
                }
                return -1;
            }
            for (int i = 0; i <= limit; i++)
            {
                byte b = name[i];
                if (b >= 0x80) return -2;
                if ((uint)(b - (byte)'A') <= (uint)('Z' - 'A')) b = (byte)(b + 32);
                if (b != first) continue;
                int verified = VerifyCandidate(name, i, foldedTerm);
                if (verified >= 0) return verified;
                if (verified == -2) return -2;
            }
            return -1;
        }


        static int VerifyCandidate(ReadOnlySpan<byte> name, int candidate, ReadOnlySpan<byte> foldedTerm)
        {
            for (int k = 1; k < foldedTerm.Length; k++)
            {
                byte b = name[candidate + k];
                if (b >= 0x80) return -2;
                if ((uint)(b - (byte)'A') <= (uint)('Z' - 'A')) b = (byte)(b + 32);
                if (b != foldedTerm[k]) return -1;
            }
            return candidate;
        }

        static int ScoreSingleCaselessUtf8(ReadOnlySpan<byte> name, ReadOnlySpan<byte> termUtf8)
        {
            if (termUtf8.IsEmpty) return name.IsEmpty ? 0 : 1;
            if (termUtf8.Length > name.Length) return -1;
            int found = name.IndexOf(termUtf8);
            if (found < 0) return -1;
            if (found != 0) return 2;
            return name.Length == termUtf8.Length ? 0 : 1;
        }
    }

    static int ScanNamesRange(
        nint dataAddress,
        nint offsetsAddress,
        int dataLength,
        int start,
        int end,
        NameQueryMatcher matcher,
        ulong queryMask,
        sbyte[] nameScores,
        CancellationToken ct)
    {
        byte* data = (byte*)dataAddress;
        byte* offsets = (byte*)offsetsAddress;
        uint dataLen = (uint)dataLength;
        int matches = 0;
        uint chunkStart = IndexV3Format.U32(offsets + (long)start * 4);
        uint chunkEnd = IndexV3Format.U32(offsets + (long)end * 4);
        if (chunkEnd < chunkStart || chunkEnd > dataLen)
            throw new InvalidDataException("无效的索引名称偏移。");
        byte* record = data + chunkStart;
        byte* dataEnd = data + dataLen;
        for (int r = start; r < end; r++)
        {
            if ((r & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
            if (record + 9 > dataEnd) throw new InvalidDataException("无效的索引名称记录。");

            int prefix;
            int utf8Length;
            byte first = record[0];
            if ((first & 0x80) == 0)
            {
                prefix = 1;
                utf8Length = first;
                if (record + 9 + utf8Length > dataEnd)
                    throw new InvalidDataException("无效的索引名称记录。");
            }
            else
            {
                prefix = 0;
                utf8Length = 0;
                int shift = 0;
                while (true)
                {
                    if (record + prefix >= dataEnd || shift > 28)
                        throw new InvalidDataException("无效的索引名称记录。");
                    byte b = record[prefix++];
                    utf8Length |= (b & 0x7F) << shift;
                    if ((b & 0x80) == 0) break;
                    shift += 7;
                }
                if (utf8Length < 0 || record + prefix + 8 + utf8Length > dataEnd)
                    throw new InvalidDataException("无效的索引名称记录。");
            }
            ulong mask = IndexV3Format.U64(record + prefix);
            if ((queryMask & ~mask) == 0)
            {
                byte* namePtr = record + prefix + 8;
                int available = (int)(dataEnd - namePtr);
                int score = matcher.Score(namePtr, utf8Length, available);
                if (score >= 0)
                {
                    nameScores[r] = (sbyte)score;
                    matches++;
                }
            }
            record += prefix + 8 + utf8Length;
        }
        if (record != data + chunkEnd) throw new InvalidDataException("无效的索引名称偏移。");
        return matches;
    }

    static long ScanEntryRange(
        IndexEntryView view,
        FilenameIndex index,
        int start,
        int end,
        sbyte[]? nameScores,
        bool hasTerms,
        bool includeHidden,
        int maxScore,
        CompiledSearchFilter filter,
        bool hasFilters,
        FilenameIndexOverlay? overlay,
        ref CandidateHeap heap,
        BaseCandidateComparer comparer,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        byte* nameData = view.NameDataPointer;
        byte* nameOffsets = view.NameOffsetsPointer;
        int nameDataLength = view.NameDataLength;
        byte* folderData = view.FolderDataPointer;
        byte* folderOffsets = view.FolderOffsetsPointer;
        int folderDataLength = view.FolderDataLength;
        long matched = 0;
        for (int i = start; i < end; i++)
        {
            if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
            uint nameRef;
            int score = 0;
            if (hasTerms)
            {
                nameRef = view.NameRef(i);
                int mapped = nameScores![nameRef];
                if (mapped < 0) continue;
                score = mapped;
                if (score > maxScore) continue;
            }
            else
            {
                nameRef = 0;
            }

            uint meta = view.Meta(i);
            if (!includeHidden && ((((meta >> IndexV3Format.MetaFlagsShift) & IndexV3Format.MetaFlagsMask) & HiddenFlags) != 0))
                continue;
            if (hasFilters && !filter.Matches(index.GetEntry(i))) continue;
            if (!hasTerms) nameRef = view.NameRef(i);
            if (overlay is not null)
            {
                uint folderId = meta & IndexV3Format.MetaFolderMask;
                if (overlay.OverridesBase(view.GetFolderString(folderId), view.GetNameString(nameRef))) continue;
            }
            matched++;
            BaseCandidate candidate = CreateCandidate(
                i, score, nameRef, meta, nameData, nameOffsets, nameDataLength, folderData, folderOffsets, folderDataLength);
            heap.Consider(in candidate, comparer);
        }
        return matched;
    }

    struct CandidateBuffer
    {
        public BaseCandidate[]? Items;
        public int Count;

        public void Add(in BaseCandidate candidate)
        {
            BaseCandidate[]? items = Items;
            if (items is null)
            {
                items = ArrayPool<BaseCandidate>.Shared.Rent(64);
                Items = items;
            }
            else if (Count == items.Length)
            {
                BaseCandidate[] bigger = ArrayPool<BaseCandidate>.Shared.Rent(items.Length * 2);
                Array.Copy(items, bigger, Count);
                ArrayPool<BaseCandidate>.Shared.Return(items);
                items = bigger;
                Items = items;
            }
            items[Count++] = candidate;
        }

        public void Dispose()
        {
            BaseCandidate[]? items = Items;
            if (items is not null)
            {
                Items = null;
                Count = 0;
                ArrayPool<BaseCandidate>.Shared.Return(items);
            }
        }
    }

    static void DisposeBuffers(CandidateBuffer[] buffers)
    {
        for (int i = 0; i < buffers.Length; i++) buffers[i].Dispose();
    }

    static void CollectMatchesRange(
        IndexEntryView view,
        int start,
        int end,
        sbyte[] nameScores,
        bool includeHidden,
        ref CandidateBuffer buffer,
        BaseCandidateComparer comparer,
        CancellationToken ct,
        out long c0,
        out long c1,
        out long c2)
    {
        ct.ThrowIfCancellationRequested();
        byte* nameData = view.NameDataPointer;
        byte* nameOffsets = view.NameOffsetsPointer;
        int nameDataLength = view.NameDataLength;
        byte* folderData = view.FolderDataPointer;
        byte* folderOffsets = view.FolderOffsetsPointer;
        int folderDataLength = view.FolderDataLength;
        long n0 = 0, n1 = 0, n2 = 0;
        for (int i = start; i < end; i++)
        {
            if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
            uint nameRef = view.NameRef(i);
            int mapped = nameScores[nameRef];
            if (mapped < 0) continue;
            uint meta = view.Meta(i);
            if (!includeHidden && ((((meta >> IndexV3Format.MetaFlagsShift) & IndexV3Format.MetaFlagsMask) & HiddenFlags) != 0))
                continue;
            if (mapped == 0)
            {
                n0++;
                BaseCandidate candidate = CreateCandidate(
                    i, 0, nameRef, meta, nameData, nameOffsets, nameDataLength, folderData, folderOffsets, folderDataLength);
                buffer.Add(in candidate);
            }
            else if (mapped == 1)
            {
                n1++;
                BaseCandidate candidate = CreateCandidate(
                    i, 1, nameRef, meta, nameData, nameOffsets, nameDataLength, folderData, folderOffsets, folderDataLength);
                buffer.Add(in candidate);
            }
            else
            {
                n2++;
            }
        }
        if (buffer.Count > 1)
        {
            BaseCandidate[] items = buffer.Items!;
            BuildBestHeap(items, buffer.Count, comparer);
        }
        c0 = n0;
        c1 = n1;
        c2 = n2;
    }

    static void CollectMatches(
        IndexEntryView view,
        int count,
        sbyte[] nameScores,
        bool includeHidden,
        BaseCandidateComparer comparer,
        CancellationToken ct,
        out long c0,
        out long c1,
        out long c2,
        out CandidateBuffer[] buffers,
        out long[] matchedCounts,
        out int chunkCount)
    {
        if (count < ParallelEntryThreshold)
        {
            chunkCount = 1;
            buffers = new CandidateBuffer[1];
            matchedCounts = new long[1];
            try
            {
                CollectMatchesRange(view, 0, count, nameScores, includeHidden, ref buffers[0], comparer, ct, out c0, out c1, out c2);
            }
            catch
            {
                DisposeBuffers(buffers);
                throw;
            }
            matchedCounts[0] = c0 + c1 + c2;
            return;
        }

        int cores = Math.Max(1, Environment.ProcessorCount);
        chunkCount = Math.Min(count, cores);
        int chunkSize = (count + chunkCount - 1) / chunkCount;
        chunkCount = (count + chunkSize - 1) / chunkSize;
        buffers = new CandidateBuffer[chunkCount];
        matchedCounts = new long[chunkCount];
        var counts0 = new long[chunkCount];
        var counts1 = new long[chunkCount];
        var counts2 = new long[chunkCount];
        var options = new ParallelOptions { CancellationToken = ct };
        int localChunkSize = chunkSize;
        long[] localMatchedCounts = matchedCounts;
        CandidateBuffer[] localBuffers = buffers;
        try
        {
            try
            {
                Parallel.For(0, chunkCount, options, chunkIndex =>
                {
                    int start = chunkIndex * localChunkSize;
                    int end = Math.Min(start + localChunkSize, count);
                    CandidateBuffer local = default;
                    try
                    {
                        CollectMatchesRange(view, start, end, nameScores, includeHidden, ref local, comparer, ct,
                            out counts0[chunkIndex], out counts1[chunkIndex], out counts2[chunkIndex]);
                        localMatchedCounts[chunkIndex] = counts0[chunkIndex] + counts1[chunkIndex] + counts2[chunkIndex];
                        localBuffers[chunkIndex] = local;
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
                throw new OperationCanceledException("The parallel entry scan was canceled.", ex, ct);
            }
        }
        catch
        {
            DisposeBuffers(buffers);
            throw;
        }
        long t0 = 0, t1 = 0, t2 = 0;
        for (int i = 0; i < chunkCount; i++)
        {
            t0 += counts0[i];
            t1 += counts1[i];
            t2 += counts2[i];
        }
        c0 = t0;
        c1 = t1;
        c2 = t2;
    }

    static void BuildBestHeap(BaseCandidate[] items, int count, BaseCandidateComparer comparer)
    {
        for (int i = (count >> 1) - 1; i >= 0; i--)
        {
            BaseCandidate item = items[i];
            int index = i;
            while (true)
            {
                int left = (index << 1) + 1;
                if (left >= count) break;
                int right = left + 1;
                int best = left;
                if (right < count && comparer.Compare(in items[right], in items[left]) < 0) best = right;
                BaseCandidate bestItem = items[best];
                if (comparer.Compare(in bestItem, in item) >= 0) break;
                items[index] = bestItem;
                index = best;
            }
            items[index] = item;
        }
    }

    static BaseCandidate PopBest(BaseCandidate[] items, ref int count, BaseCandidateComparer comparer)
    {
        BaseCandidate result = items[0];
        int remaining = count - 1;
        count = remaining;
        if (remaining > 0)
        {
            BaseCandidate last = items[remaining];
            int index = 0;
            while (true)
            {
                int left = (index << 1) + 1;
                if (left >= remaining) break;
                int right = left + 1;
                int best = left;
                if (right < remaining && comparer.Compare(in items[right], in items[left]) < 0) best = right;
                BaseCandidate bestItem = items[best];
                if (comparer.Compare(in bestItem, in last) >= 0) break;
                items[index] = bestItem;
                index = best;
            }
            items[index] = last;
        }
        return result;
    }

    static BaseCandidate[] MergePartHeaps(
        BaseCandidate[][] parts,
        int[] partCounts,
        long[] matchedCounts,
        int chunkCount,
        int limit,
        BaseCandidateComparer comparer,
        CancellationToken ct,
        out long matched,
        bool buildHeaps = true)
    {
        long totalMatched = 0;
        int totalCandidates = 0;
        for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
        {
            totalMatched += matchedCounts[chunkIndex];
            totalCandidates += partCounts[chunkIndex];
        }
        matched = totalMatched;
        int keep = Math.Min(limit, totalCandidates);
        if (keep == 0) return [];

        if (buildHeaps)
        {
            if (chunkCount > 1 && totalCandidates > chunkCount * 2)
            {
                var options = new ParallelOptions { CancellationToken = ct };
                try
                {
                    Parallel.For(0, chunkCount, options, chunkIndex =>
                    {
                        int partCount = partCounts[chunkIndex];
                        if (partCount > 1) BuildBestHeap(parts[chunkIndex], partCount, comparer);
                    });
                }
                catch (AggregateException ex) when (ParallelCancelHelper.IsCancellationOnly(ex))
                {
                    throw new OperationCanceledException("The parallel entry scan was canceled.", ex, ct);
                }
            }
            else
            {
                for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
                {
                    int partCount = partCounts[chunkIndex];
                    if (partCount > 1) BuildBestHeap(parts[chunkIndex], partCount, comparer);
                }
            }
        }

        Span<int> topHeap = chunkCount <= 128 ? stackalloc int[chunkCount] : new int[chunkCount];
        int heapCount = 0;
        for (int chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
        {
            if (partCounts[chunkIndex] == 0) continue;
            int index = heapCount++;
            while (index > 0)
            {
                int parent = (index - 1) >> 1;
                int parentPart = topHeap[parent];
                if (comparer.Compare(in parts[parentPart][0], in parts[chunkIndex][0]) <= 0) break;
                topHeap[index] = parentPart;
                index = parent;
            }
            topHeap[index] = chunkIndex;
        }

        var result = new BaseCandidate[keep];
        for (int outIndex = 0; outIndex < keep; outIndex++)
        {
            if ((outIndex & 1023) == 0) ct.ThrowIfCancellationRequested();
            int partIndex = topHeap[0];
            BaseCandidate[] part = parts[partIndex];
            int partCount = partCounts[partIndex];
            result[outIndex] = PopBest(part, ref partCount, comparer);
            partCounts[partIndex] = partCount;
            if (partCount > 0)
            {
                topHeap[0] = partIndex;
            }
            else
            {
                heapCount--;
                if (heapCount == 0) break;
                topHeap[0] = topHeap[heapCount];
            }
            int rootPart = topHeap[0];
            int rootIndex = 0;
            while (true)
            {
                int left = (rootIndex << 1) + 1;
                if (left >= heapCount) break;
                int right = left + 1;
                int bestChild = left;
                if (right < heapCount && comparer.Compare(in parts[topHeap[right]][0], in parts[topHeap[left]][0]) < 0)
                    bestChild = right;
                int childPart = topHeap[bestChild];
                if (comparer.Compare(in parts[childPart][0], in parts[rootPart][0]) >= 0) break;
                topHeap[rootIndex] = childPart;
                rootIndex = bestChild;
            }
            topHeap[rootIndex] = rootPart;
        }
        return result;
    }

    static BaseCandidate[] ScanEntries(
        in IndexEntryView view,
        FilenameIndex index,
        int count,
        int limit,
        sbyte[]? nameScores,
        bool hasTerms,
        bool includeHidden,
        CompiledSearchFilter filter,
        bool hasFilters,
        FilenameIndexOverlay? overlay,
        int matchedNameCount,
        CancellationToken ct,
        out long matched)
    {
        var comparer = new BaseCandidateComparer(view);
        IndexEntryView scanView = view;
        int maxScore = 2;
        if (TwoPhaseCollection && hasTerms && !hasFilters && overlay is null && limit > 1 && count > limit &&
            matchedNameCount >= (long)limit * 4)
        {
            // Many distinct names match: collect score 0/1 match indexes in one pass. If those
            // already fill the limit, skip the full entry scan and build candidates from indexes.
            CollectMatches(view, count, nameScores!, includeHidden, comparer, ct,
                out long c0, out long c1, out _, out CandidateBuffer[] buffers, out long[] collectedMatched,
                out int collectedChunks);
            try
            {
                if (c0 >= limit || c0 + c1 >= limit)
                {
                    var preparedParts = new BaseCandidate[collectedChunks][];
                    var preparedCounts = new int[collectedChunks];
                    for (int chunkIndex = 0; chunkIndex < collectedChunks; chunkIndex++)
                    {
                        CandidateBuffer buffer = buffers[chunkIndex];
                        if (buffer.Count == 0) continue;
                        preparedParts[chunkIndex] = buffer.Items!;
                        preparedCounts[chunkIndex] = buffer.Count;
                    }
                    return MergePartHeaps(preparedParts, preparedCounts, collectedMatched, collectedChunks, limit, comparer, ct, out matched, buildHeaps: false);
                }
            }
            finally
            {
                DisposeBuffers(buffers);
            }
        }
        if (count < ParallelEntryThreshold || limit <= 1)
        {
            BaseCandidate[] rented = ArrayPool<BaseCandidate>.Shared.Rent(limit);
            try
            {
                var heap = new CandidateHeap(rented, limit);
                matched = ScanEntryRange(view, index, 0, count, nameScores, hasTerms, includeHidden, maxScore, filter, hasFilters, overlay, ref heap, comparer, ct);
                var result = new BaseCandidate[heap.Count];
                Array.Copy(rented, result, result.Length);
                Array.Sort(result, comparer);
                return result;
            }
            finally
            {
                ArrayPool<BaseCandidate>.Shared.Return(rented);
            }
        }

        int cores = Math.Max(1, Environment.ProcessorCount);
        int chunkCount = Math.Min(count, cores);
        int chunkSize = (count + chunkCount - 1) / chunkCount;
        chunkCount = (count + chunkSize - 1) / chunkSize;

        var parts = new BaseCandidate[chunkCount][];
        var partCounts = new int[chunkCount];
        var matchedCounts = new long[chunkCount];
        var options = new ParallelOptions { CancellationToken = ct };
        try
        {
            try
            {
                Parallel.For(0, chunkCount, options, chunkIndex =>
                {
                    int start = chunkIndex * chunkSize;
                    int end = Math.Min(start + chunkSize, count);
                    BaseCandidate[] rented = ArrayPool<BaseCandidate>.Shared.Rent(limit);
                    try
                    {
                        var heap = new CandidateHeap(rented, limit);
                        long localMatched = ScanEntryRange(
                            scanView, index, start, end, nameScores, hasTerms, includeHidden, maxScore, filter, hasFilters, overlay,
                            ref heap, comparer, ct);
                        matchedCounts[chunkIndex] = localMatched;
                        partCounts[chunkIndex] = heap.Count;
                        parts[chunkIndex] = rented;
                    }
                    catch
                    {
                        ArrayPool<BaseCandidate>.Shared.Return(rented);
                        throw;
                    }
                });
            }
            catch (AggregateException ex) when (ParallelCancelHelper.IsCancellationOnly(ex))
            {
                throw new OperationCanceledException("The parallel entry scan was canceled.", ex, ct);
            }
            return MergePartHeaps(parts, partCounts, matchedCounts, chunkCount, limit, comparer, ct, out matched);
        }
        finally
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is not null) ArrayPool<BaseCandidate>.Shared.Return(parts[i]);
            }
        }
    }

    public static SearchOutcome Search(
        FilenameIndex index,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        TimeSpan elapsed,
        CancellationToken ct,
        FilenameIndexOverlay? overlay = null)
    {
        ct.ThrowIfCancellationRequested();
        if (query.IsEmpty)
            return new SearchOutcome(index.Root, query.Raw, [], index.DirectoriesScanned, false, elapsed, null, FromIndex: true);

        IndexEntryView view = index.View;
        string root = index.Root;
        bool truncated = index.Truncated;
        int termCount = query.Terms.Count;
        bool hasFilters = query.HasFilters;
        CompiledSearchFilter filter = hasFilters ? CompiledSearchFilter.Compile(query) : default;

        int limit = maxResults > 0 ? maxResults : 1;
        bool legacyZeroLimit = maxResults <= 0;
        bool hasOverlay = overlay is { IsEmpty: false };
        int count = view.EntryCount;

        sbyte[]? nameScores = null;
        int matchedNames = 0;
        int matchedNameCount = 0;
        BaseCandidate[] baseCandidates;
        long matched;

        try
        {
            if (termCount > 0)
            {
                int distinctCount = view.DistinctNameCount;
                if (distinctCount > 0)
                {
                    string[] terms = new string[termCount];
                    ulong queryMask = 0;
                    for (int t = 0; t < termCount; t++)
                    {
                        string term = query.Terms[t];
                        terms[t] = term;
                        queryMask |= NameMask.ComputeQuery(term.AsSpan());
                    }
                    var matcher = new NameQueryMatcher(terms);
                    nameScores = ArrayPool<sbyte>.Shared.Rent(distinctCount);
                    Array.Fill(nameScores, (sbyte)-1, 0, distinctCount);

                    nint dataAddress = (nint)view.NameDataPointer;
                    nint offsetsAddress = (nint)view.NameOffsetsPointer;
                    int dataLength = view.NameDataLength;
                    sbyte[] scores = nameScores;
                    if (distinctCount >= ParallelNameThreshold)
                    {
                        int cores = Math.Max(1, Environment.ProcessorCount);
                        int chunkSize = Math.Clamp(distinctCount / (cores * 2), 8192, 65536);
                        int localMatches = 0;
                        ParallelRanges.ForEachChunk(distinctCount, chunkSize, (start, end) =>
                        {
                            int local = ScanNamesRange(dataAddress, offsetsAddress, dataLength, start, end, matcher, queryMask, scores, ct);
                            if (local > 0) Interlocked.Add(ref localMatches, local);
                        }, ct);
                        matchedNameCount = localMatches;
                    }
                    else
                    {
                        matchedNameCount = ScanNamesRange(dataAddress, offsetsAddress, dataLength, 0, distinctCount, matcher, queryMask, nameScores, ct);
                    }
                    matchedNames = matchedNameCount > 0 ? 1 : 0;
                }
            }

            if (legacyZeroLimit)
            {
                bool found = false;
                BaseCandidate first = default;
                if (termCount == 0 || matchedNames != 0)
                {
                    for (int i = 0; i < count; i++)
                    {
                        if ((i & CancellationCheckMask) == 0) ct.ThrowIfCancellationRequested();
                        int score = 0;
                        uint nameRef;
                        if (termCount > 0)
                        {
                            nameRef = view.NameRef(i);
                            int mapped = nameScores![nameRef];
                            if (mapped < 0) continue;
                            score = mapped;
                        }
                        else
                        {
                            nameRef = view.NameRef(i);
                        }
                        uint meta = view.Meta(i);
                        if (!includeHidden && ((((meta >> IndexV3Format.MetaFlagsShift) & IndexV3Format.MetaFlagsMask) & HiddenFlags) != 0))
                            continue;
                        if (hasFilters && !filter.Matches(index.GetEntry(i))) continue;
                        if (overlay is not null)
                        {
                            uint folderId = meta & IndexV3Format.MetaFolderMask;
                            if (overlay.OverridesBase(view.GetFolderString(folderId), view.GetNameString(nameRef))) continue;
                        }
                        first = CreateCandidate(
                            i, score, nameRef, meta, view.NameDataPointer, view.NameOffsetsPointer, view.NameDataLength,
                            view.FolderDataPointer, view.FolderOffsetsPointer, view.FolderDataLength);
                        found = true;
                        break;
                    }
                }
                else
                {
                    ct.ThrowIfCancellationRequested();
                }
                baseCandidates = found ? [first] : [];
                matched = found ? 1 : 0;
            }
            else if (termCount > 0 && matchedNames == 0)
            {
                ct.ThrowIfCancellationRequested();
                baseCandidates = [];
                matched = 0;
            }
            else if (count <= 0)
            {
                ct.ThrowIfCancellationRequested();
                baseCandidates = [];
                matched = 0;
            }
            else
            {
                int baseLimit = Math.Min(limit, count);
                baseCandidates = ScanEntries(
                    view, index, count, baseLimit, nameScores, termCount > 0, includeHidden,
                    filter, hasFilters, hasOverlay ? overlay : null, matchedNameCount, ct, out matched);
            }
        }
        finally
        {
            if (nameScores is not null) ArrayPool<sbyte>.Shared.Return(nameScores);
        }

        var hits = new List<SearchHit>(baseCandidates.Length);
        if (!hasOverlay)
        {
            int folderCount = view.FolderCount;
            bool cacheFolders = baseCandidates.Length > 1 && folderCount > 0 && folderCount <= MaxCachedFolders;
            string?[]? folderCache = null;
            string?[]? fullFolderCache = null;
            if (cacheFolders)
            {
                folderCache = ArrayPool<string?>.Shared.Rent(folderCount);
                fullFolderCache = ArrayPool<string?>.Shared.Rent(folderCount);
                Array.Clear(folderCache, 0, folderCount);
                Array.Clear(fullFolderCache, 0, folderCount);
            }
            try
            {
                for (int i = 0; i < baseCandidates.Length; i++)
                {
                    BaseCandidate candidate = baseCandidates[i];
                    string folder;
                    string fullFolder;
                    uint folderId = candidate.FolderId;
                    if (cacheFolders)
                    {
                        string? cachedRel = folderCache![folderId];
                        if (cachedRel is null)
                        {
                            cachedRel = view.GetFolderString(folderId);
                            folderCache[folderId] = cachedRel;
                            fullFolderCache![folderId] = cachedRel.Length == 0 ? root : Path.Combine(root, cachedRel);
                        }
                        folder = cachedRel;
                        fullFolder = fullFolderCache![folderId]!;
                    }
                    else
                    {
                        folder = view.GetFolderString(folderId);
                        fullFolder = folder.Length == 0 ? root : Path.Combine(root, folder);
                    }
                    hits.Add(ToHitBase(view, root, in candidate, folder, fullFolder));
                }
            }
            finally
            {
                if (folderCache is not null)
                {
                    Array.Clear(folderCache, 0, folderCount);
                    ArrayPool<string?>.Shared.Return(folderCache);
                }
                if (fullFolderCache is not null)
                {
                    Array.Clear(fullFolderCache, 0, folderCount);
                    ArrayPool<string?>.Shared.Return(fullFolderCache);
                }
            }
            truncated = truncated || (legacyZeroLimit ? hits.Count > 0 : matched >= limit);
            return new SearchOutcome(
                root, query.Raw, hits, index.DirectoriesScanned, truncated, elapsed, null, FromIndex: true,
                FilterSummary: hasFilters ? query.FilterSummary : null,
                FilterLabels: hasFilters ? query.FilterLabels : null,
                Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
        }

        var best = new PriorityQueue<SearchHit, SearchHit>(WorstFirstComparer.Instance);
        for (int i = 0; i < baseCandidates.Length; i++)
        {
            BaseCandidate candidate = baseCandidates[i];
            SearchHit hit = ToHitBase(view, root, in candidate);
            best.Enqueue(hit, hit);
        }

        var cachedRelative = (string?)null;
        var cachedFolder = (string?)null;
        if (!(legacyZeroLimit && baseCandidates.Length > 0))
        {
            foreach (IndexEntry entry in overlay!.Upserts.Values)
            {
                ct.ThrowIfCancellationRequested();
                if (!includeHidden && entry.IsEffectivelyHidden) continue;
                int score;
                if (termCount == 0) score = 0;
                else
                {
                    score = query.ScoreName(entry.Name);
                    if (score < 0) continue;
                }
                if (hasFilters && !filter.Matches(entry)) continue;
                ConsiderOverlay(entry, entry.RelativeFolder, score);
                if (legacyZeroLimit && best.Count >= 1) break;
            }
        }

        void ConsiderOverlay(in IndexEntry item, string relativeFolder, int score)
        {
            matched++;
            if (best.Count < limit)
            {
                SearchHit hit = new(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), relativeFolder, score);
                best.Enqueue(hit, hit);
                return;
            }
            best.TryPeek(out SearchHit? worst, out _);
            if (worst is null) return;
            if (CompareOverlay(in item, relativeFolder, score, worst) < 0)
            {
                _ = best.Dequeue();
                SearchHit hit = new(ToFileEntry(item, root, ref cachedRelative, ref cachedFolder), relativeFolder, score);
                best.Enqueue(hit, hit);
            }
        }

        while (best.Count > 0) hits.Add(best.Dequeue());
        FileSearchService.SortHits(hits);
        truncated = truncated || (legacyZeroLimit ? hits.Count > 0 : matched >= limit);
        return new SearchOutcome(
            root, query.Raw, hits, index.DirectoriesScanned, truncated, elapsed, null, FromIndex: true,
            FilterSummary: hasFilters ? query.FilterSummary : null,
            FilterLabels: hasFilters ? query.FilterLabels : null,
            Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
    }

    static BaseCandidate CreateCandidate(
        int index,
        int score,
        uint nameRef,
        uint meta,
        byte* nameData,
        byte* nameOffsets,
        int nameDataLength,
        byte* folderData,
        byte* folderOffsets,
        int folderDataLength)
    {
        uint start = IndexV3Format.U32(nameOffsets + (long)nameRef * 4);
        uint end = IndexV3Format.U32(nameOffsets + (long)(nameRef + 1) * 4);
        if (end < start || end > (uint)nameDataLength)
            throw new InvalidDataException("无效的索引名称偏移。");
        int recordLength = (int)(end - start);
        byte* record = nameData + start;
        int prefix = 0;
        while (prefix < recordLength && (record[prefix] & 0x80) != 0) prefix++;
        prefix += 9;
        if (prefix > recordLength) throw new InvalidDataException("无效的索引名称记录。");

        uint folderId = meta & IndexV3Format.MetaFolderMask;
        uint folderStart = IndexV3Format.U32(folderOffsets + (long)folderId * 4);
        uint folderEnd = IndexV3Format.U32(folderOffsets + (long)(folderId + 1) * 4);
        if (folderEnd < folderStart || folderEnd > (uint)folderDataLength)
            throw new InvalidDataException("无效的索引目录偏移。");
        int depth = 0;
        if (folderEnd > folderStart)
        {
            depth = 1;
            byte* folderPtr = folderData + folderStart;
            int folderLength = (int)(folderEnd - folderStart);
            byte separator = (byte)Path.DirectorySeparatorChar;
            for (int k = 0; k < folderLength; k++)
                if (folderPtr[k] == separator) depth++;
        }
        return new BaseCandidate(index, score, record + prefix, recordLength - prefix, meta, depth);
    }

    static ReadOnlySpan<byte> FastFolderUtf8(in IndexEntryView view, uint folderId)
    {
        byte* offsets = view.FolderOffsetsPointer;
        uint start = IndexV3Format.U32(offsets + (long)folderId * 4);
        uint end = IndexV3Format.U32(offsets + (long)(folderId + 1) * 4);
        if (end < start || end > (uint)view.FolderDataLength)
            throw new InvalidDataException("无效的索引目录偏移。");
        return new ReadOnlySpan<byte>(view.FolderDataPointer + start, (int)(end - start));
    }

    static SearchHit ToHitBase(in IndexEntryView view, string root, in BaseCandidate candidate, string folder, string fullFolder)
    {
        string name = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(candidate.NamePtr, candidate.NameLength));
        byte flags = candidate.Flags;
        bool isDir = (flags & 1) != 0;
        string path = Path.Combine(fullFolder, name);
        string? extension = isDir ? null : Path.GetExtension(name);
        FileEntry entry = new(path, name, extension, isDir, (flags & 2) != 0, (flags & 4) != 0, (flags & 8) != 0,
            view.Size(candidate.Index), new DateTime(view.ModifiedTicks(candidate.Index)),
            new DateTime(view.CreatedTicks(candidate.Index)), candidate.Kind, null);
        return new SearchHit(entry, folder, candidate.Score);
    }

    static SearchHit ToHitBase(in IndexEntryView view, string root, in BaseCandidate candidate)
    {
        string folder = view.GetFolderString(candidate.FolderId);
        string fullFolder = folder.Length == 0 ? root : Path.Combine(root, folder);
        return ToHitBase(view, root, in candidate, folder, fullFolder);
    }

    static bool TryCompareNaturalUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int i = 0, j = 0;
        int xLength = x.Length, yLength = y.Length;
        while (i < xLength && j < yLength)
        {
            byte a = x[i], b = y[j];
            if (a < 0x80 && b < 0x80)
            {
                if (IsAsciiDigit(a) && IsAsciiDigit(b))
                {
                    int ai = i, bj = j;
                    while (ai < xLength && x[ai] == (byte)'0') ai++;
                    while (bj < yLength && y[bj] == (byte)'0') bj++;
                    int ae = ai;
                    while (ae < xLength && IsAsciiDigit(x[ae])) ae++;
                    int be = bj;
                    while (be < yLength && IsAsciiDigit(y[be])) be++;
                    int alen = ae - ai, blen = be - bj;
                    if (alen != blen)
                    {
                        result = alen.CompareTo(blen);
                        return true;
                    }
                    for (int k = 0; k < alen; k++)
                    {
                        if (x[ai + k] != y[bj + k])
                        {
                            result = x[ai + k].CompareTo(y[bj + k]);
                            return true;
                        }
                    }
                    int zeroA = ai - i, zeroB = bj - j;
                    if (zeroA != zeroB)
                    {
                        result = zeroA.CompareTo(zeroB);
                        return true;
                    }
                    i = ae;
                    j = be;
                    continue;
                }
                byte ua = FoldAsciiByte(a), ub = FoldAsciiByte(b);
                if (ua != ub)
                {
                    result = ua.CompareTo(ub);
                    return true;
                }
                i++;
                j++;
                continue;
            }

            if (a < 0x80)
            {
                if (TryReadCaselessBmpUtf8(y, j, out _, out int cy))
                {
                    result = ((int)FoldAsciiByte(a)).CompareTo(cy);
                    return true;
                }
                result = 0;
                return false;
            }
            if (b < 0x80)
            {
                if (TryReadCaselessBmpUtf8(x, i, out _, out int cx))
                {
                    result = cx.CompareTo((int)FoldAsciiByte(b));
                    return true;
                }
                result = 0;
                return false;
            }
            if (TryReadCaselessBmpUtf8(x, i, out int nextX, out int codeX) &&
                TryReadCaselessBmpUtf8(y, j, out int nextY, out int codeY))
            {
                if (codeX != codeY)
                {
                    result = codeX.CompareTo(codeY);
                    return true;
                }
                i = nextX;
                j = nextY;
                continue;
            }
            result = 0;
            return false;
        }
        result = (xLength - i).CompareTo(yLength - j);
        return true;
    }

    static bool TryReadCaselessBmpUtf8(ReadOnlySpan<byte> value, int index, out int nextIndex, out int codepoint)
    {
        nextIndex = index;
        codepoint = 0;
        int length = value.Length;
        if ((uint)index >= (uint)length) return false;
        byte b0 = value[index];
        int cp;
        int advance;
        if (b0 < 0x80)
        {
            cp = b0;
            advance = 1;
        }
        else if (b0 < 0xE0)
        {
            if (b0 < 0xC2 || index + 1 >= length) return false;
            byte b1 = value[index + 1];
            if ((b1 & 0xC0) != 0x80) return false;
            cp = ((b0 & 0x1F) << 6) | (b1 & 0x3F);
            if (cp < 0x80) return false;
            advance = 2;
        }
        else if (b0 < 0xF0)
        {
            if (index + 2 >= length) return false;
            byte b1 = value[index + 1], b2 = value[index + 2];
            if ((b1 & 0xC0) != 0x80 || (b2 & 0xC0) != 0x80) return false;
            cp = ((b0 & 0x0F) << 12) | ((b1 & 0x3F) << 6) | (b2 & 0x3F);
            if (cp < 0x800 || (cp >= 0xD800 && cp <= 0xDFFF)) return false;
            advance = 3;
        }
        else
        {
            return false;
        }

        if (!IsCaselessBmpRange(cp)) return false;
        nextIndex = index + advance;
        codepoint = cp;
        return true;
    }

    // BMP ranges whose characters are fixed points of invariant upper/lower casing, so ordinal
    // UTF-8 code point order matches NaturalStringComparer's char.ToUpperInvariant comparison.
    static bool IsCaselessBmpRange(int cp)
    {
        return (cp >= 0x3000 && cp <= 0x30FF) ||
               (cp >= 0x3400 && cp <= 0x4DBF) ||
               (cp >= 0x4E00 && cp <= 0x9FFF) ||
               (cp >= 0xAC00 && cp <= 0xD7A3) ||
               (cp >= 0xF900 && cp <= 0xFAFF);
    }

    static bool TryCompareOrdinalIgnoreCaseUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int length = Math.Min(x.Length, y.Length);
        for (int i = 0; i < length; i++)
        {
            byte a = x[i], b = y[i];
            if (a >= 0x80 || b >= 0x80)
            {
                result = 0;
                return false;
            }
            byte ua = FoldAsciiByte(a), ub = FoldAsciiByte(b);
            if (ua != ub)
            {
                result = ua.CompareTo(ub);
                return true;
            }
        }
        result = x.Length.CompareTo(y.Length);
        return true;
    }

    static bool TryCompareOrdinalUtf8(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, out int result)
    {
        int length = Math.Min(x.Length, y.Length);
        for (int i = 0; i < length; i++)
        {
            byte a = x[i], b = y[i];
            if (a >= 0x80 || b >= 0x80)
            {
                result = 0;
                return false;
            }
            if (a != b)
            {
                result = a.CompareTo(b);
                return true;
            }
        }
        result = x.Length.CompareTo(y.Length);
        return true;
    }

    static bool IsAsciiDigit(byte value) => (uint)(value - (byte)'0') <= 9u;

    static byte FoldAsciiByte(byte value) =>
        (uint)(value - (byte)'a') <= (uint)('z' - 'a') ? (byte)(value - 32) : value;

    static int CompareNaturalFallback(ReadOnlySpan<byte> xUtf8, ReadOnlySpan<byte> yUtf8)
    {
        Span<char> nameBufferX = stackalloc char[1024];
        Span<char> nameBufferY = stackalloc char[1024];
        ReadOnlySpan<char> nameX = DecodeUtf8(xUtf8, nameBufferX, out _);
        ReadOnlySpan<char> nameY = DecodeUtf8(yUtf8, nameBufferY, out _);
        return NaturalStringComparer.Instance.Compare(nameX, nameY);
    }

    static int CompareFolderFallback(ReadOnlySpan<byte> xUtf8, ReadOnlySpan<byte> yUtf8)
    {
        Span<char> folderBufferX = stackalloc char[1024];
        Span<char> folderBufferY = stackalloc char[1024];
        ReadOnlySpan<char> folderX = DecodeUtf8(xUtf8, folderBufferX, out _);
        ReadOnlySpan<char> folderY = DecodeUtf8(yUtf8, folderBufferY, out _);
        return folderX.CompareTo(folderY, StringComparison.OrdinalIgnoreCase);
    }

    static int CompareNameOrdinalFallback(ReadOnlySpan<byte> xUtf8, ReadOnlySpan<byte> yUtf8)
    {
        Span<char> nameBufferX = stackalloc char[1024];
        Span<char> nameBufferY = stackalloc char[1024];
        ReadOnlySpan<char> nameX = DecodeUtf8(xUtf8, nameBufferX, out _);
        ReadOnlySpan<char> nameY = DecodeUtf8(yUtf8, nameBufferY, out _);
        return nameX.SequenceCompareTo(nameY);
    }

    static ReadOnlySpan<char> DecodeUtf8(ReadOnlySpan<byte> utf8, Span<char> buffer, out string? longValue)
    {
        longValue = null;
        if (utf8.Length <= buffer.Length)
        {
            int length = Encoding.UTF8.GetChars(utf8, buffer);
            return buffer[..length];
        }
        longValue = Encoding.UTF8.GetString(utf8);
        return longValue.AsSpan();
    }

    static int CompareOverlay(in IndexEntry item, string relativeFolder, int score, SearchHit worst)
    {
        int c = score.CompareTo(worst.Score);
        if (c != 0) return c;
        c = Depth(relativeFolder).CompareTo(Depth(worst.RelativeFolder));
        if (c != 0) return c;
        c = NaturalStringComparer.Instance.Compare(item.Name, worst.Entry.Name);
        if (c != 0) return c;
        c = string.Compare(relativeFolder, worst.RelativeFolder, StringComparison.OrdinalIgnoreCase);
        if (c != 0) return c;
        c = string.Compare(item.Name, worst.Entry.Name, StringComparison.Ordinal);
        if (c != 0) return c;
        c = item.Size.CompareTo(worst.Entry.Size);
        if (c != 0) return c;
        c = item.ModifiedTicks.CompareTo(worst.Entry.Modified.Ticks);
        if (c != 0) return c;
        c = item.CreatedTicks.CompareTo(worst.Entry.Created.Ticks);
        if (c != 0) return c;
        return ((int)item.Kind).CompareTo((int)worst.Entry.Kind);
    }

    static int Depth(string relativeFolder)
    {
        if (relativeFolder.Length == 0) return 0;
        int depth = 1;
        for (int i = 0; i < relativeFolder.Length; i++)
            if (relativeFolder[i] == Path.DirectorySeparatorChar) depth++;
        return depth;
    }

    static FileEntry ToFileEntry(in IndexEntry item, string root, ref string? cachedRelative, ref string? cachedFolder)
    {
        string relative = item.RelativeFolder;
        string folder;
        if (relative.Length == 0) folder = root;
        else if (cachedFolder is not null && (ReferenceEquals(relative, cachedRelative) || string.Equals(relative, cachedRelative, StringComparison.Ordinal)))
            folder = cachedFolder;
        else { folder = Path.Combine(root, relative); cachedRelative = relative; cachedFolder = folder; }
        string path = Path.Combine(folder, item.Name);
        string? extension;
        if (item.IsDirectory) extension = null;
        else if (item.Extension is { Length: > 0 } storedExtension && item.Name.EndsWith(storedExtension, StringComparison.Ordinal))
            extension = storedExtension;
        else extension = Path.GetExtension(item.Name);
        return new FileEntry(path, item.Name, extension, item.IsDirectory, item.IsHidden, item.IsSystem, item.IsReparsePoint,
            item.Size, item.Modified, item.Created, item.Kind, null);
    }

    readonly struct CompiledSearchFilter
    {
        readonly ulong _kindMask;
        readonly string[]? _extensions;
        readonly SearchSizeFilter? _size;
        readonly SearchModifiedFilter? _modified;
        readonly bool _hasKinds;
        readonly bool _hasExtensions;
        CompiledSearchFilter(ulong kindMask, bool hasKinds, string[]? extensions, SearchSizeFilter? size, SearchModifiedFilter? modified)
        {
            _kindMask = kindMask; _hasKinds = hasKinds; _extensions = extensions;
            _hasExtensions = extensions is { Length: > 0 }; _size = size; _modified = modified;
        }
        public static CompiledSearchFilter Compile(SearchQuery query)
        {
            ulong kindMask = 0;
            IReadOnlyList<FileKind> kinds = query.Kinds;
            for (int i = 0; i < kinds.Count; i++)
            {
                uint value = (uint)(int)kinds[i];
                if (value < 64) kindMask |= 1UL << (int)value;
            }
            IReadOnlyList<string> extensions = query.Extensions;
            var arr = extensions.Count == 0 ? null : new string[extensions.Count];
            for (int i = 0; i < extensions.Count; i++) arr![i] = extensions[i];
            return new CompiledSearchFilter(kindMask, kinds.Count > 0, arr, query.Size, query.Modified);
        }
        public bool Matches(in IndexEntry item)
        {
            if (_hasKinds)
            {
                uint kind = (uint)(int)item.Kind;
                if (kind >= 64 || (_kindMask & (1UL << (int)kind)) == 0) return false;
            }
            if (_hasExtensions)
            {
                if (item.IsDirectory || string.IsNullOrEmpty(item.Extension)) return false;
                bool found = false;
                for (int i = 0; i < _extensions!.Length; i++)
                    if (string.Equals(item.Extension, _extensions[i], StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                if (!found) return false;
            }
            if (_size is not null && (item.IsDirectory || !_size.Matches(item.Size))) return false;
            if (_modified is not null && !_modified.Matches(item.Modified)) return false;
            return true;
        }
    }
}
