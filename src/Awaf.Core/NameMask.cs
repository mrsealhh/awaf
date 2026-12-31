using System.Buffers;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Computes a compact 42-bit prefilter mask for names and query terms.
/// </summary>
/// <remarks>
/// Layout of the <see cref="ulong"/> mask (all other bits are reserved and always zero):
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

    /// <summary>Union of every defined bit (42 bits).</summary>
    public const ulong AllDefinedBitsMask =
        LetterMask | DigitMask | NonAsciiMask | SpaceMask | DotMask | DashMask | UnderscoreMask | OtherAsciiMask;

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
            for (int i = 0; i < utf8.Length; i++)
                asciiMask |= ClassifyAscii(utf8[i]);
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
        return mask;
    }

    /// <summary>Computes the prefilter mask of a UTF-16 name or query.</summary>
    public static ulong Compute(ReadOnlySpan<char> chars)
    {
        if (chars.IsEmpty) return 0;

        ulong mask = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (c < 0x80)
            {
                mask |= ClassifyAscii((byte)c);
            }
            else
            {
                mask |= ClassifyNonAscii(c);
            }
        }
        return mask;
    }

    /// <summary>
    /// Builds the required-character mask for a query. Every character of a substring query must
    /// appear in the name, so the query mask is simply the union of all query character classes.
    /// </summary>
    public static ulong ComputeQuery(ReadOnlySpan<char> query) => Compute(query);

    /// <summary>UTF-8 overload of <see cref="ComputeQuery(ReadOnlySpan{char})"/>.</summary>
    public static ulong ComputeQuery(ReadOnlySpan<byte> utf8Query) => Compute(utf8Query);

    /// <summary>
    /// Returns true when <paramref name="nameMask"/> has every class bit present in
    /// <paramref name="queryMask"/>. A false result proves no OrdinalIgnoreCase substring match exists;
    /// a true result still requires the real matcher.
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
