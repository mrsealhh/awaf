using System.Buffers;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Allocation-free substring, multi-term and optional subsequence matching helpers over UTF-16
/// and UTF-8 names. All default matching follows
/// <c>string.IndexOf(term, StringComparison.OrdinalIgnoreCase)</c> semantics and is intended to be
/// paired with <see cref="NameMask"/> as a prefilter.
/// </summary>
/// <remarks>
/// Allocation behavior: ASCII-only inputs are lowered into a stack buffer (up to
/// <see cref="StackBufferLimit"/> bytes/chars) and searched with the vectorized
/// <see cref="MemoryExtensions.IndexOf(ReadOnlySpan{char}, ReadOnlySpan{char}, StringComparison)"/>
/// path. Longer spans and non-ASCII names rent from <see cref="ArrayPool{T}"/> and return the buffer
/// before returning; no per-name managed allocations or string creations occur.
/// </remarks>
public static class NameMatcher
{
    const int StackBufferLimit = 256;

    public static bool IsAscii(ReadOnlySpan<byte> value) => Ascii.IsValid(value);

    public static bool IsAscii(ReadOnlySpan<char> value) => Ascii.IsValid(value);

    /// <summary>Case-insensitive ordinal substring index in UTF-16 code units, or -1.</summary>
    public static int IndexOf(ReadOnlySpan<char> name, ReadOnlySpan<char> term)
        => name.IndexOf(term, StringComparison.OrdinalIgnoreCase);

    /// <summary>Case-insensitive ordinal substring index in UTF-16 code units, or -1.</summary>
    public static bool Contains(ReadOnlySpan<char> name, ReadOnlySpan<char> term)
        => IndexOf(name, term) >= 0;

    /// <summary>
    /// Case-insensitive ordinal substring index (in UTF-16 code units) over a UTF-8 name, or -1.
    /// Uses an ASCII byte fast path when both name and term are ASCII; otherwise decodes the name
    /// into a stack/pooled char buffer and applies UTF-16 <see cref="StringComparison.OrdinalIgnoreCase"/>.
    /// </summary>
    public static int IndexOfUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<char> term)
    {
        if (term.IsEmpty) return 0;
        if (term.Length > nameUtf8.Length) return -1;
        if (Ascii.IsValid(nameUtf8) && IsAscii(term))
            return IndexOfAsciiCore(nameUtf8, term);

        int maxChars = nameUtf8.Length;
        char[]? rented = null;
        Span<char> chars = maxChars <= StackBufferLimit
            ? stackalloc char[maxChars]
            : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            int length = Encoding.UTF8.GetChars(nameUtf8, chars);
            return chars[..length].IndexOf(term, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>Case-insensitive ordinal substring containment over a UTF-8 name.</summary>
    public static bool ContainsUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<char> term)
        => IndexOfUtf8(nameUtf8, term) >= 0;

    /// <summary>
    /// Single-term score matching the existing search engine: 0 = whole name equals term,
    /// 1 = name starts with term, 2 = term occurs elsewhere, -1 = no match.
    /// </summary>
    public static int ScoreSingle(ReadOnlySpan<char> name, ReadOnlySpan<char> term)
    {
        int found = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (found < 0) return -1;
        if (found != 0) return 2;
        return name.Length == term.Length ? 0 : 1;
    }

    /// <summary>UTF-8 overload of <see cref="ScoreSingle(ReadOnlySpan{char}, ReadOnlySpan{char})"/>.</summary>
    public static int ScoreSingleUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<char> term)
    {
        if (Ascii.IsValid(nameUtf8) && IsAscii(term))
        {
            if (term.IsEmpty) return nameUtf8.IsEmpty ? 0 : 1;
            if (term.Length > nameUtf8.Length) return -1;
            int found = IndexOfAsciiCore(nameUtf8, term);
            if (found < 0) return -1;
            if (found != 0) return 2;
            return nameUtf8.Length == term.Length ? 0 : 1;
        }

        int maxChars = nameUtf8.Length;
        char[]? rented = null;
        Span<char> chars = maxChars <= StackBufferLimit
            ? stackalloc char[maxChars]
            : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            int length = Encoding.UTF8.GetChars(nameUtf8, chars);
            return ScoreSingle(chars[..length], term);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Multi-term score matching the existing search engine: every term must occur; 0 when the name
    /// equals the space-joined terms, 1 when it starts with the first term, otherwise 2; -1 when any
    /// term is missing. An empty term list scores 0.
    /// </summary>
    public static int ScoreMultiple(ReadOnlySpan<char> name, ReadOnlySpan<string> terms)
    {
        if (terms.IsEmpty) return 0;

        for (int t = 0; t < terms.Length; t++)
        {
            if (name.IndexOf(terms[t].AsSpan(), StringComparison.OrdinalIgnoreCase) < 0)
                return -1;
        }

        if (EqualsJoinedIgnoreCase(name, terms)) return 0;
        return name.StartsWith(terms[0].AsSpan(), StringComparison.OrdinalIgnoreCase) ? 1 : 2;
    }

    /// <summary>UTF-8 overload of <see cref="ScoreMultiple(ReadOnlySpan{char}, ReadOnlySpan{string})"/>.</summary>
    public static int ScoreMultipleUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<string> terms)
    {
        if (terms.IsEmpty) return 0;
        if (Ascii.IsValid(nameUtf8) && AllTermsAscii(terms))
            return ScoreMultipleAsciiUtf8(nameUtf8, terms);

        int maxChars = nameUtf8.Length;
        char[]? rented = null;
        Span<char> chars = maxChars <= StackBufferLimit
            ? stackalloc char[maxChars]
            : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            int length = Encoding.UTF8.GetChars(nameUtf8, chars);
            return ScoreMultiple(chars[..length], terms);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>True when every term occurs in the name (equivalent to <see cref="ScoreMultiple"/> &gt;= 0).</summary>
    public static bool ContainsAll(ReadOnlySpan<char> name, ReadOnlySpan<string> terms)
    {
        for (int t = 0; t < terms.Length; t++)
        {
            if (name.IndexOf(terms[t].AsSpan(), StringComparison.OrdinalIgnoreCase) < 0)
                return false;
        }
        return true;
    }

    /// <summary>UTF-8 overload of <see cref="ContainsAll(ReadOnlySpan{char}, ReadOnlySpan{string})"/>.</summary>
    public static bool ContainsAllUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<string> terms)
    {
        if (terms.IsEmpty) return true;
        if (Ascii.IsValid(nameUtf8) && AllTermsAscii(terms))
            return ContainsAllAsciiUtf8(nameUtf8, terms);

        int maxChars = nameUtf8.Length;
        char[]? rented = null;
        Span<char> chars = maxChars <= StackBufferLimit
            ? stackalloc char[maxChars]
            : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            int length = Encoding.UTF8.GetChars(nameUtf8, chars);
            return ContainsAll(chars[..length], terms);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Optional non-contiguous subsequence matcher (fuzzy mode), clearly separate from the default
    /// substring semantics. Characters of <paramref name="query"/> must appear in order within
    /// <paramref name="name"/> using ordinal ignore-case comparison. Returns false when impossible.
    /// On success <paramref name="score"/> is a deterministic quality rank where lower is better:
    /// <c>startIndex * 1024 + totalSkippedCharacters</c> (0 for a contiguous match at the start).
    /// This helper is not used by the default substring/search scoring path.
    /// </summary>
    public static bool TryScoreSubsequence(ReadOnlySpan<char> name, ReadOnlySpan<char> query, out int score)
    {
        if (query.IsEmpty)
        {
            score = 0;
            return true;
        }

        int queryIndex = 0;
        int start = -1;
        int last = -1;
        int gaps = 0;
        for (int i = 0; i < name.Length && queryIndex < query.Length; i++)
        {
            if (!FoldEquals(name[i], query[queryIndex])) continue;
            if (queryIndex == 0) start = i;
            else gaps += i - last - 1;
            last = i;
            queryIndex++;
        }

        if (queryIndex != query.Length)
        {
            score = -1;
            return false;
        }

        score = start * 1024 + gaps;
        return true;
    }

    /// <summary>UTF-8 overload of <see cref="TryScoreSubsequence(ReadOnlySpan{char}, ReadOnlySpan{char}, out int)"/>.</summary>
    public static bool TryScoreSubsequenceUtf8(ReadOnlySpan<byte> nameUtf8, ReadOnlySpan<char> query, out int score)
    {
        if (query.IsEmpty)
        {
            score = 0;
            return true;
        }

        int maxChars = nameUtf8.Length;
        char[]? rented = null;
        Span<char> chars = maxChars <= StackBufferLimit
            ? stackalloc char[maxChars]
            : (rented = ArrayPool<char>.Shared.Rent(maxChars));
        try
        {
            int length = Encoding.UTF8.GetChars(nameUtf8, chars);
            return TryScoreSubsequence(chars[..length], query, out score);
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented);
        }
    }

    static int IndexOfAsciiCore(ReadOnlySpan<byte> name, ReadOnlySpan<char> term)
    {
        int nameLength = name.Length;
        int termLength = term.Length;
        byte[]? rentedName = null;
        Span<byte> lowerNameSlot = nameLength <= StackBufferLimit
            ? stackalloc byte[nameLength]
            : (rentedName = ArrayPool<byte>.Shared.Rent(nameLength));
        byte[]? rentedTerm = null;
        Span<byte> lowerTermSlot = termLength <= StackBufferLimit
            ? stackalloc byte[termLength]
            : (rentedTerm = ArrayPool<byte>.Shared.Rent(termLength));
        Span<byte> lowerName = lowerNameSlot[..nameLength];
        Span<byte> lowerTerm = lowerTermSlot[..termLength];
        try
        {
            for (int i = 0; i < nameLength; i++) lowerName[i] = FoldAscii(name[i]);
            for (int i = 0; i < termLength; i++) lowerTerm[i] = FoldAscii((byte)term[i]);
            return lowerName.IndexOf(lowerTerm);
        }
        finally
        {
            if (rentedName is not null) ArrayPool<byte>.Shared.Return(rentedName);
            if (rentedTerm is not null) ArrayPool<byte>.Shared.Return(rentedTerm);
        }
    }

    static bool ContainsAllAsciiUtf8(ReadOnlySpan<byte> name, ReadOnlySpan<string> terms)
    {
        int nameLength = name.Length;
        int maxTermLength = 0;
        for (int t = 0; t < terms.Length; t++)
            if (terms[t].Length > maxTermLength) maxTermLength = terms[t].Length;

        byte[]? rentedName = null;
        Span<byte> lowerNameSlot = nameLength <= StackBufferLimit
            ? stackalloc byte[nameLength]
            : (rentedName = ArrayPool<byte>.Shared.Rent(nameLength));
        byte[]? rentedTerm = null;
        Span<byte> lowerTermSlot = maxTermLength <= StackBufferLimit
            ? stackalloc byte[maxTermLength]
            : (rentedTerm = ArrayPool<byte>.Shared.Rent(maxTermLength));
        Span<byte> lowerName = lowerNameSlot[..nameLength];
        Span<byte> lowerTerm = lowerTermSlot[..maxTermLength];
        try
        {
            for (int i = 0; i < nameLength; i++) lowerName[i] = FoldAscii(name[i]);
            for (int t = 0; t < terms.Length; t++)
            {
                string term = terms[t];
                if (term.Length == 0) continue;
                if (term.Length > nameLength) return false;
                Span<byte> termBuffer = lowerTerm[..term.Length];
                for (int i = 0; i < term.Length; i++) termBuffer[i] = FoldAscii((byte)term[i]);
                if (lowerName.IndexOf(termBuffer) < 0) return false;
            }
            return true;
        }
        finally
        {
            if (rentedName is not null) ArrayPool<byte>.Shared.Return(rentedName);
            if (rentedTerm is not null) ArrayPool<byte>.Shared.Return(rentedTerm);
        }
    }

    static int ScoreMultipleAsciiUtf8(ReadOnlySpan<byte> name, ReadOnlySpan<string> terms)
    {
        if (!ContainsAllAsciiUtf8(name, terms)) return -1;

        int nameLength = name.Length;
        byte[]? rentedName = null;
        Span<byte> lowerNameSlot = nameLength <= StackBufferLimit
            ? stackalloc byte[nameLength]
            : (rentedName = ArrayPool<byte>.Shared.Rent(nameLength));
        Span<byte> lowerName = lowerNameSlot[..nameLength];
        try
        {
            for (int i = 0; i < nameLength; i++) lowerName[i] = FoldAscii(name[i]);
            if (EqualsJoinedAscii(lowerName, terms)) return 0;
            return StartsWithAscii(lowerName, terms[0]) ? 1 : 2;
        }
        finally
        {
            if (rentedName is not null) ArrayPool<byte>.Shared.Return(rentedName);
        }
    }

    static bool EqualsJoinedAscii(ReadOnlySpan<byte> lowerName, ReadOnlySpan<string> terms)
    {
        int position = 0;
        for (int t = 0; t < terms.Length; t++)
        {
            string term = terms[t];
            if (position + term.Length > lowerName.Length) return false;
            for (int i = 0; i < term.Length; i++)
                if (lowerName[position + i] != FoldAscii((byte)term[i])) return false;
            position += term.Length;
            if (t < terms.Length - 1)
            {
                if (position >= lowerName.Length || lowerName[position] != (byte)' ') return false;
                position++;
            }
        }
        return position == lowerName.Length;
    }

    static bool StartsWithAscii(ReadOnlySpan<byte> lowerName, string firstTerm)
    {
        if (firstTerm.Length > lowerName.Length) return false;
        for (int i = 0; i < firstTerm.Length; i++)
            if (lowerName[i] != FoldAscii((byte)firstTerm[i])) return false;
        return true;
    }

    static bool EqualsJoinedIgnoreCase(ReadOnlySpan<char> name, ReadOnlySpan<string> terms)
    {
        int position = 0;
        for (int t = 0; t < terms.Length; t++)
        {
            ReadOnlySpan<char> term = terms[t].AsSpan();
            if (position + term.Length > name.Length) return false;
            if (!name.Slice(position, term.Length).Equals(term, StringComparison.OrdinalIgnoreCase)) return false;
            position += term.Length;
            if (t < terms.Length - 1)
            {
                if (position >= name.Length || name[position] != ' ') return false;
                position++;
            }
        }
        return position == name.Length;
    }

    static bool AllTermsAscii(ReadOnlySpan<string> terms)
    {
        for (int t = 0; t < terms.Length; t++)
            if (!Ascii.IsValid(terms[t].AsSpan())) return false;
        return true;
    }

    static byte FoldAscii(byte value)
        => (uint)(value - (byte)'A') <= (uint)('Z' - 'A') ? (byte)(value | 0x20) : value;

    static bool FoldEquals(char left, char right)
    {
        if (left == right) return true;
        if (left < 0x80 && right < 0x80)
        {
            return (uint)(left - 'A') <= (uint)('Z' - 'A')
                ? (left | 0x20) == right
                : (uint)(right - 'A') <= (uint)('Z' - 'A') && (right | 0x20) == left;
        }
        return char.ToUpperInvariant(left) == char.ToUpperInvariant(right);
    }
}
