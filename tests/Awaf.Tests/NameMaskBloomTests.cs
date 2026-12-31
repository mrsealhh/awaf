using System.Text;
using Awaf.Core;
using Xunit;

namespace Awaf.Tests;

public sealed class NameMaskBloomTests
{
    [Fact]
    public void SignatureBits_PopulatedOnlyForAsciiQueriesOfAtLeastTwoBytes()
    {
        Assert.Equal(0UL, NameMask.ComputeQuery("").SignatureOnly());
        Assert.Equal(0UL, NameMask.ComputeQuery("r").SignatureOnly());
        Assert.Equal(0UL, NameMask.ComputeQuery("R").SignatureOnly());
        Assert.Equal(0UL, NameMask.ComputeQuery("报告").SignatureOnly());
        Assert.Equal(0UL, NameMask.ComputeQuery("reporté").SignatureOnly());
        Assert.Equal(0UL, NameMask.ComputeQuery("r😀").SignatureOnly());

        ulong lower = NameMask.ComputeQuery("report");
        ulong upper = NameMask.ComputeQuery("REPORT");
        Assert.NotEqual(0UL, lower & NameMask.SignatureMask);
        Assert.Equal(lower, upper);
        Assert.Equal(NameMask.ComputeQuery("报告"), NameMask.ComputeQuery("报告") & NameMask.ClassMask);

        // Class bits remain intact when signature bits are present.
        Assert.NotEqual(0UL, lower & NameMask.LetterBit('r'));
        Assert.NotEqual(0UL, lower & NameMask.LetterBit('t'));
        Assert.Equal(0UL, lower & NameMask.LetterBit('z'));
        Assert.Equal(0UL, lower & NameMask.DigitMask);
    }

    [Fact]
    public void Signature_MatchesAsciiCaseInsensitiveBigrams_AndRejectsNonContiguousLetters()
    {
        ulong query = NameMask.ComputeQuery("report");
        Assert.True(NameMask.CouldMatch(query, NameMask.Compute("report.txt")));
        Assert.True(NameMask.CouldMatch(query, NameMask.Compute("xxRePoRtYY")));
        Assert.True(NameMask.CouldMatch(query, NameMask.Compute("中文REPORT😀.doc")));
        Assert.True(NameMask.CouldMatch(query, NameMask.Compute("café-report-é")));

        // Letters alone satisfy the class bits, but the bigram signature rejects scattered letters.
        Assert.False(NameMask.CouldMatch(query, NameMask.Compute("rxexpxoxrxt")));
        Assert.False(NameMask.CouldMatch(query, NameMask.Compute("r-e-p-o-r-t")));
    }

    [Fact]
    public void Compute_Utf16AndUtf8Agree_IncludingLongNames()
    {
        string longName = string.Concat(Enumerable.Repeat("AbC_中文é-😀9.tmp/", 200)) + "RePoRt";
        string[] values =
        [
            "", "a", "abc", "AbC_09-.txt", "café.txt", "中文文档-😀.doc", "ſK", "Kelvin",
            "REPORT", "年度报告-2026.PDF", longName,
        ];
        foreach (string value in values)
        {
            ulong charMask = NameMask.Compute(value.AsSpan());
            ulong utf8Mask = NameMask.Compute(Encoding.UTF8.GetBytes(value));
            Assert.Equal(charMask, utf8Mask);
            Assert.Equal(NameMask.ComputeQuery(value.AsSpan()), NameMask.ComputeQuery(Encoding.UTF8.GetBytes(value)));
            Assert.Equal(0UL, charMask & ~NameMask.AllDefinedBitsMask);
        }

        Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery("report"), NameMask.Compute(longName.AsSpan())));
    }

    [Fact]
    public void Randomized_AsciiAndUnicodeQueries_HaveNoFalseNegatives()
    {
        var rng = new Random(20261231);
        string[] atoms = ["a", "B", "c", "R", "e", "P", "o", "r", "t", "-", "_", ".", "0", "9", "中", "文", "é", "😀", " ", "ſ", "K"];
        string[] asciiQueries = ["report", "RePoRt", "abc", "x", "z9", "aa", "中", "report-", "-report", "eP", "ttt"];
        int positives = 0;
        for (int iteration = 0; iteration < 4000; iteration++)
        {
            string query = (iteration % 5) switch
            {
                0 => asciiQueries[iteration % asciiQueries.Length],
                1 => RandomAscii(rng, rng.Next(1, 10)),
                _ => RandomMixed(rng, rng.Next(0, 8)),
            };
            // Mix pure ASCII, non-ASCII surroundings, and exact case-flipped insertions.
            string name;
            if (iteration % 3 == 0)
            {
                string prefix = RandomMixed(rng, rng.Next(0, 5));
                string suffix = RandomMixed(rng, rng.Next(0, 5));
                name = prefix + query + suffix;
            }
            else if (iteration % 3 == 1)
            {
                var parts = new List<string>();
                int count = rng.Next(0, 12);
                for (int i = 0; i < count; i++) parts.Add(atoms[rng.Next(atoms.Length)]);
                if (rng.Next(4) == 0) parts.Insert(rng.Next(parts.Count + 1), query);
                name = string.Concat(parts);
            }
            else
            {
                name = RandomMixed(rng, rng.Next(0, 16));
            }

            // Case-flip ASCII characters in name and query to stress case folding.
            name = FlipAsciiCase(rng, name);
            if (iteration % 4 == 0) query = FlipAsciiCase(rng, query);

            byte[] nameUtf8 = Encoding.UTF8.GetBytes(name);
            byte[] queryUtf8 = Encoding.UTF8.GetBytes(query);
            ulong nameMaskChar = NameMask.Compute(name.AsSpan());
            ulong nameMaskUtf8 = NameMask.Compute(nameUtf8);
            ulong queryMaskChar = NameMask.ComputeQuery(query.AsSpan());
            ulong queryMaskUtf8 = NameMask.ComputeQuery(queryUtf8);

            Assert.Equal(nameMaskChar, nameMaskUtf8);
            Assert.Equal(queryMaskChar, queryMaskUtf8);

            if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                positives++;
                Assert.True(
                    NameMask.CouldMatch(queryMaskChar, nameMaskChar),
                    $"False negative for name='{name}' query='{query}' name=0x{nameMaskChar:X16} query=0x{queryMaskChar:X16}");
            }
        }

        Assert.True(positives > 800, $"Expected many positive probes, got {positives}.");
    }

    [Fact]
    public void ExplicitCaseVariations_WithUnicodeSurroundings_AreNeverRejected()
    {
        const string query = "report";
        string[] names =
        [
            "report",
            "REPORT",
            "RePoRt",
            "xxreportxx",
            "中文report😀",
            "日本語REPORT.txt",
            "😀RePoRt😀",
            "café-report-2026",
            "prefix_中_RePoRt_尾.docx",
            new string('x', 1200) + "RePoRt" + new string('y', 1200),
        ];
        ulong queryMask = NameMask.ComputeQuery(query);
        foreach (string name in names)
        {
            ulong mask = NameMask.Compute(Encoding.UTF8.GetBytes(name));
            Assert.True(NameMask.CouldMatch(queryMask, mask), $"Rejected matching name '{name}'.");
            Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery(Encoding.UTF8.GetBytes(name)), mask));
        }
        foreach (string name in names)
        {
            string upperQuery = query.ToUpperInvariant();
            ulong mask = NameMask.Compute(name.AsSpan());
            Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery(upperQuery), mask), $"Rejected matching name '{name}'.");
        }
    }

    [Fact]
    public void NonAsciiQueries_StillMatchThroughClassBits()
    {
        (string Name, string Query)[] pairs =
        [
            ("年度报告.docx", "报告"),
            ("年度报告.docx", "年度"),
            ("客户资料-2026.xlsx", "客户"),
            ("café.txt", "café"),
            ("CAFÉ.TXT", "café"),
            ("😀notes😀", "notes"),
            ("ſpecial", "special"),
        ];
        foreach ((string name, string query) in pairs)
        {
            byte[] nameUtf8 = Encoding.UTF8.GetBytes(name);
            ulong nameMask = NameMask.Compute(nameUtf8);
            ulong queryMask = NameMask.ComputeQuery(query);
            if (name.Contains(query, StringComparison.OrdinalIgnoreCase))
                Assert.True(NameMask.CouldMatch(queryMask, nameMask), $"Rejected '{name}' for query '{query}'.");
        }
        Assert.Equal(0UL, NameMask.ComputeQuery("报告") & NameMask.SignatureMask);
        Assert.False(NameMask.CouldMatch(NameMask.ComputeQuery("报告"), NameMask.Compute("report.txt")));
    }

    [Fact]
    public void MatcherScores_RemainEquivalent_WhenPrefilterPasses()
    {
        string[] names =
        [
            "report", "REPORT.txt", "annual report-0123", "中文report😀", "café.txt",
            "年度报告.docx", "ſpecial", "rxexpxoxrxt", new string('r', 100) + "eport",
        ];
        string[] queries = ["report", "REPORT", "report-0123", "报告", "café", "special", "zzz"];
        foreach (string name in names)
        {
            byte[] nameUtf8 = Encoding.UTF8.GetBytes(name);
            ulong nameMask = NameMask.Compute(nameUtf8);
            foreach (string query in queries)
            {
                ulong queryMask = NameMask.ComputeQuery(query.AsSpan());
                int utf8Score = NameMatcher.ScoreSingleUtf8(nameUtf8, query.AsSpan());
                int charScore = NameMatcher.ScoreSingle(name.AsSpan(), query.AsSpan());
                Assert.Equal(charScore, utf8Score);
                if (NameMatcher.ContainsUtf8(nameUtf8, query.AsSpan()))
                {
                    Assert.True(utf8Score >= 0);
                    Assert.True(NameMask.CouldMatch(queryMask, nameMask), $"Prefilter rejected '{name}' for '{query}'.");
                }
                else
                {
                    Assert.Equal(-1, utf8Score);
                }
            }
        }
    }

    static string RandomAscii(Random rng, int length)
    {
        const string alphabet = "abcdeRrEePpOoTt-_.09 ";
        var chars = new char[length];
        for (int i = 0; i < chars.Length; i++) chars[i] = alphabet[rng.Next(alphabet.Length)];
        return new string(chars);
    }

    static string RandomMixed(Random rng, int length)
    {
        string[] atoms = ["a", "B", "c", "R", "e", "P", "o", "r", "t", "-", "_", ".", "0", "9", "中", "文", "é", "😀", " ", "ſ", "K"];
        var sb = new StringBuilder();
        for (int i = 0; i < length; i++) sb.Append(atoms[rng.Next(atoms.Length)]);
        return sb.ToString();
    }

    static string FlipAsciiCase(Random rng, string value)
    {
        var chars = value.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            if ((chars[i] & 0x80) != 0 || rng.Next(2) == 0) continue;
            if (chars[i] >= 'a' && chars[i] <= 'z') chars[i] = (char)(chars[i] - 32);
            else if (chars[i] >= 'A' && chars[i] <= 'Z') chars[i] = (char)(chars[i] + 32);
        }
        return new string(chars);
    }
}

static class NameMaskTestExtensions
{
    public static ulong SignatureOnly(this ulong mask) => mask & NameMask.SignatureMask;
}
