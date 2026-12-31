using System.Buffers;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Computes a compact 64-bit prefilter mask for names and query terms.
/// </summary>
/// <remarks>
/// Layout of the <see cref="ulong"/> mask:
/// <list type="bullet">
/// <item><description>bits 0..41: character-class bits (see below)</description></item>
/// <item><description>bits 42..63: 22-bit Bloom signature of lowercased UTF-8 byte bigrams</description></item>
/// </list>
/// Character-class layout (bits 0..41):
/// <list type="bullet">
/// <item><description>bits 0..25: ASCII letters a-z after invariant case folding (A and a share a bit)</description></item>
/// <item><description>bits 26..35: ASCII digits 0-9</description></item>
/// <item><description>bit 36: any character that stays non-ASCII after invariant case folding</description></item>
/// <item><description>bit 37: ASCII space</description></item>
/// <item><description>bit 38: ASCII dot '.'</description></item>
/// <item><description>bit 39: ASCII dash '-'</description></item>
/// <item><description>bit 40: ASCII underscore '_'</description></item>
/// <item><description>bit 41: any other ASCII character (punctuation, path separators, control chars)</description></item>
/// </list>
/// This is a <b>prefilter only</b>, never a matcher. <see cref="CouldMatch(ulong, ulong)"/> returning
/// true means the name <i>may</i> contain the query; returning false guarantees that an
/// <see cref="StringComparison.OrdinalIgnoreCase"/> substring search cannot match, so the name can be
/// skipped cheaply. Classification folds through invariant case mappings; characters whose
/// mappings land in ASCII (such as U+017F LATIN SMALL LETTER LONG S or U+212A KELVIN SIGN) use the
/// ASCII class bit, which may produce a harmless false positive but never a false negative.
/// <para>
/// The signature bits hash every adjacent pair of bytes of the name after folding ASCII A-Z to a-z
/// (non-ASCII UTF-8 bytes are left unchanged). Query signatures are only populated for pure-ASCII
/// queries of at least two bytes so that a case-insensitive ASCII substring match always implies
/// that every query bigram appears in the name. Non-ASCII queries leave the signature bits zero and
/// rely on the class bits, avoiding case-folding false negatives.
/// </para>
/// </remarks>
public static class NameMask
{
    public const int LetterBitOffset = 0;
    public const int DigitBitOffset = 26;
    public const int NonAsciiBit = 36;
    public const int SpaceBit = 37;
    public const int DotBit = 38;
    public const int DashBit = 39;
    public const int UnderscoreBit = 40;
    public const int OtherAsciiBit = 41;

    /// <summary>Mask covering all 26 letter bits (a-z).</summary>
    public const ulong LetterMask = (1UL << 26) - 1;

    /// <summary>Mask covering all 10 digit bits (0-9).</summary>
    public const ulong DigitMask = ((1UL << 10) - 1) << DigitBitOffset;

    /// <summary>Bit set when a character remains non-ASCII after invariant uppercase folding.</summary>
    public const ulong NonAsciiMask = 1UL << NonAsciiBit;
    public const ulong SpaceMask = 1UL << SpaceBit;
    public const ulong DotMask = 1UL << DotBit;
    public const ulong DashMask = 1UL << DashBit;
    public const ulong UnderscoreMask = 1UL << UnderscoreBit;
    public const ulong OtherAsciiMask = 1UL << OtherAsciiBit;

    public const int SignatureBitOffset = 42;
    public const int SignatureBitCount = 22;

    /// <summary>Mask covering all 22 Bloom signature bits (bits 42..63).</summary>
    public const ulong SignatureMask = ((1UL << SignatureBitCount) - 1) << SignatureBitOffset;

    /// <summary>Mask covering the 42 character-class bits (bits 0..41).</summary>
    public const ulong ClassMask =
        LetterMask | DigitMask | NonAsciiMask | SpaceMask | DotMask | DashMask | UnderscoreMask | OtherAsciiMask;

    /// <summary>Union of every defined bit (all 64 bits).</summary>
    public const ulong AllDefinedBitsMask = ClassMask | SignatureMask;

    /// <summary>Returns the single letter bit for an ASCII letter ('a'..'z' or 'A'..'Z').</summary>
    public static ulong LetterBit(char letter)
    {
        if (letter >= 'a' && letter <= 'z') letter = (char)(letter - 32);
        if (letter < 'A' || letter > 'Z') throw new ArgumentOutOfRangeException(nameof(letter), "Expected an ASCII letter.");
        return 1UL << (LetterBitOffset + (letter - 'A'));
    }

    /// <summary>Returns the single digit bit for an ASCII digit '0'..'9'.</summary>
    public static ulong DigitBit(char digit)
    {
        if (digit < '0' || digit > '9') throw new ArgumentOutOfRangeException(nameof(digit), "Expected an ASCII digit.");
        return 1UL << (DigitBitOffset + (digit - '0'));
    }

    /// <summary>Computes the prefilter mask of a UTF-8 encoded name or query.</summary>
    public static ulong Compute(ReadOnlySpan<byte> utf8)
    {
        if (utf8.IsEmpty) return 0;

        if (Ascii.IsValid(utf8))
        {
            ulong asciiMask = 0;
            byte firstByte = utf8[0];
            asciiMask |= ClassifyAscii(firstByte);
            byte previousFolded = FoldAscii(firstByte);
            for (int i = 1; i < utf8.Length; i++)
            {
                byte current = utf8[i];
                asciiMask |= ClassifyAscii(current);
                byte currentFolded = FoldAscii(current);
                asciiMask |= BigramBit(previousFolded, currentFolded);
                previousFolded = currentFolded;
            }
            return asciiMask;
        }

        ulong mask = 0;
        ReadOnlySpan<byte> rest = utf8;
        while (!rest.IsEmpty)
        {
            OperationStatus status = Rune.DecodeFromUtf8(rest, out Rune rune, out int consumed);
            if (status != OperationStatus.Done)
            {
                // Invalid UTF-8: be conservative and treat it as non-ASCII. The matcher decodes
                // with replacement characters, which are also classified as non-ASCII.
                mask |= NonAsciiMask;
                rest = rest[(consumed > 0 ? consumed : 1)..];
                continue;
            }

            if (rune.IsAscii)
            {
                mask |= ClassifyAscii((byte)rune.Value);
            }
            else if (rune.IsBmp)
            {
                mask |= ClassifyNonAscii((char)rune.Value);
            }
            else
            {
                mask |= NonAsciiMask;
            }

            rest = rest[consumed..];
        }

        if (utf8.Length >= 2)
        {
            byte previousFolded = FoldAscii(utf8[0]);
            for (int i = 1; i < utf8.Length; i++)
            {
                byte currentFolded = FoldAscii(utf8[i]);
                mask |= BigramBit(previousFolded, currentFolded);
                previousFolded = currentFolded;
            }
        }
        return mask;
    }

    /// <summary>Computes the prefilter mask of a UTF-16 name or query.</summary>
    public static ulong Compute(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty) return 0;

        // Encode to UTF-8 so UTF-16 and UTF-8 inputs produce identical masks, including the
        // bigram signature, which is defined over normalized UTF-8 bytes. Invalid surrogates are
        // replaced exactly as Encoding.UTF8 does, matching the bytes stored in the index.
        int maxBytes = Encoding.UTF8.GetMaxByteCount(chars.Length);
        if (maxBytes <= 512)
        {
            Span<byte> utf8 = stackalloc byte[maxBytes];
            int length = Encoding.UTF8.GetBytes(chars, utf8);
            return Compute(utf8[..length]);
        }

        byte[] rented = ArrayPool<byte>.Shared.Rent(maxBytes);
        try
        {
            int length = Encoding.UTF8.GetBytes(chars, rented);
            return Compute(rented.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Builds the required-character mask for a query. Every character of a substring query must
    /// appear in the name, so the query mask is simply the union of all query character classes.
    /// </summary>
    public static ulong ComputeQuery(ReadOnlySpan<char> query)
    {
        ulong mask = Compute(query);
        if (query.Length < 2 || !Ascii.IsValid(query)) mask &= ~SignatureMask;
        return mask;
    }

    /// <summary>UTF-8 overload of <see cref="ComputeQuery(ReadOnlySpan{char})"/>.</summary>
    public static ulong ComputeQuery(ReadOnlySpan<byte> utf8Query)
    {
        ulong mask = Compute(utf8Query);
        if (utf8Query.Length < 2 || !Ascii.IsValid(utf8Query)) mask &= ~SignatureMask;
        return mask;
    }

    /// <summary>
    /// Returns true when <paramref name="nameMask"/> has every prefilter bit (class and Bloom
    /// signature) present in <paramref name="queryMask"/>. A false result proves no
    /// OrdinalIgnoreCase substring match exists; a true result still requires the real matcher.
    /// </summary>
    public static bool CouldMatch(ulong queryMask, ulong nameMask) => (queryMask & ~nameMask) == 0;

    static ulong ClassifyNonAscii(char c)
    {
        // Be deliberately conservative: if either invariant case mapping lands in ASCII
        // (for example U+017F -> 'S' or U+212A -> 'k'), use that ASCII class bit instead of
        // the generic non-ASCII bit. This can only create harmless false positives.
        char upper = char.ToUpperInvariant(c);
        if (upper < 0x80) return ClassifyAscii((byte)upper);
        char lower = char.ToLowerInvariant(c);
        if (lower < 0x80) return ClassifyAscii((byte)lower);
        return NonAsciiMask;
    }

    static byte FoldAscii(byte b)
    {
        if (b >= (byte)'A' && b <= (byte)'Z') return (byte)(b + 32);
        return b;
    }

    static ulong BigramBit(byte first, byte second)
    {
        uint pair = ((uint)first << 8) | second;
        uint h = pair * 2654435761u;
        h ^= h >> 16;
        int index = (int)(((ulong)h * SignatureBitCount) >> 32);
        return 1UL << (SignatureBitOffset + index);
    }

    static ulong ClassifyAscii(byte b)
    {
        if (b >= (byte)'a' && b <= (byte)'z') b = (byte)(b - 32);
        if (b >= (byte)'A' && b <= (byte)'Z') return 1UL << (LetterBitOffset + (b - 'A'));
        if (b >= (byte)'0' && b <= (byte)'9') return 1UL << (DigitBitOffset + (b - '0'));
        return b switch
        {
            (byte)' ' => SpaceMask,
            (byte)'.' => DotMask,
            (byte)'-' => DashMask,
            (byte)'_' => UnderscoreMask,
            _ => OtherAsciiMask,
        };
    }
}
