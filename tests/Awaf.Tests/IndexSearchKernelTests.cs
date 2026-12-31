using System.Diagnostics;
using System.Text;
using Awaf.Core;
using Xunit.Abstractions;

namespace Awaf.Tests;

public sealed class IndexSearchKernelTests
{
    readonly ITestOutputHelper _output;

    public IndexSearchKernelTests(ITestOutputHelper output) => _output = output;

    // ---------------------------------------------------------------- NameMask

    [Fact]
    public void NameMask_KnownBits_AreStable()
    {
        Assert.Equal(0UL, NameMask.Compute(""));
        Assert.Equal(0UL, NameMask.Compute(ReadOnlySpan<byte>.Empty));

        // Letters fold case and share a bit.
        Assert.Equal(NameMask.LetterBit('a'), NameMask.Compute("a"));
        Assert.Equal(NameMask.Compute("a"), NameMask.Compute("A"));
        Assert.Equal(NameMask.LetterBit('z'), NameMask.Compute("Z"));
        Assert.Equal((NameMask.LetterBit('a') | NameMask.LetterBit('c') | NameMask.LetterBit('z')), NameMask.Compute("aCz") & ~NameMask.SignatureMask);
        Assert.Equal(
            NameMask.LetterMask,
            NameMask.Compute("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ") & ~NameMask.SignatureMask);
        Assert.Equal(NameMask.LetterMask, NameMask.Compute("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ") & NameMask.LetterMask);

        // Digits.
        Assert.Equal(NameMask.DigitBit('0'), NameMask.Compute("0"));
        Assert.Equal(NameMask.DigitBit('9'), NameMask.Compute("9"));
        Assert.Equal(NameMask.DigitMask, NameMask.Compute("0123456789") & ~NameMask.SignatureMask);

        // Non-ASCII.
        Assert.Equal(NameMask.NonAsciiMask, NameMask.Compute("é") & ~NameMask.SignatureMask);
        Assert.Equal(NameMask.NonAsciiMask, NameMask.Compute("中") & ~NameMask.SignatureMask);
        Assert.Equal(NameMask.NonAsciiMask, NameMask.Compute("😀") & ~NameMask.SignatureMask);

        // Separators / classes.
        Assert.Equal(NameMask.SpaceMask, NameMask.Compute(" "));
        Assert.Equal(NameMask.DotMask, NameMask.Compute("."));
        Assert.Equal(NameMask.DashMask, NameMask.Compute("-"));
        Assert.Equal(NameMask.UnderscoreMask, NameMask.Compute("_"));
        Assert.Equal(NameMask.OtherAsciiMask, NameMask.Compute("/"));
        Assert.Equal(NameMask.OtherAsciiMask, NameMask.Compute("("));
        Assert.Equal(0UL, NameMask.Compute("\0") & ~NameMask.OtherAsciiMask);

        // UTF-8 and UTF-16 masks agree.
        foreach (string value in new[] { "", "abc", "AbC_09-.txt", "café.txt", "中文文档-😀.doc", "ſK" })
            Assert.Equal(NameMask.Compute(value.AsSpan()), NameMask.Compute(Encoding.UTF8.GetBytes(value)));

        // Prefilter decisions.
        Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery("abc"), NameMask.Compute("xxABCxx")));
        Assert.False(NameMask.CouldMatch(NameMask.ComputeQuery("abc"), NameMask.Compute("abx")));
        Assert.False(NameMask.CouldMatch(NameMask.ComputeQuery("é"), NameMask.Compute("e")));
        Assert.False(NameMask.CouldMatch(NameMask.ComputeQuery("外"), NameMask.Compute("abc")));
        // Both CJK characters share the single non-ASCII bit: the mask is a prefilter, not a matcher.
        Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery("外"), NameMask.Compute("中")));
        Assert.True(NameMask.CouldMatch(0, 0));
        Assert.True(NameMask.CouldMatch(0, NameMask.AllDefinedBitsMask));

        // Classification conservatively folds through both invariant case mappings: U+017F maps
        // to 'S' and U+212A maps to 'k'. These extra letter bits can only yield false positives.
        Assert.Equal(NameMask.LetterBit('s'), NameMask.Compute("ſ") & ~NameMask.SignatureMask);
        Assert.Equal(NameMask.LetterBit('k'), NameMask.Compute("K") & ~NameMask.SignatureMask);
        Assert.Equal(NameMask.ComputeQuery("s"), NameMask.ComputeQuery("ſ"));
        Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery("ſ"), NameMask.Compute("s")));
        Assert.True(NameMask.CouldMatch(NameMask.Compute("s"), NameMask.Compute("ſ")));
        Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery("K"), NameMask.Compute("k")));
        foreach ((string name, string query) in new[] { ("K", "K"), ("K", "k"), ("S", "ſ"), ("ſ", "s"), ("ß", "SS") })
        {
            if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                Assert.True(NameMask.CouldMatch(NameMask.ComputeQuery(query), NameMask.Compute(name)));
        }
    }

    [Fact]
    public void NameMask_HasNoFalseNegatives_OnRandomizedMixedUnicode()
    {
        var rng = new Random(20261231);
        int positives = 0;
        const int iterations = 2500;

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            string name;
            string query;
            if ((iteration & 1) == 0)
            {
                query = RandomText(rng, 1, 6);
                name = RandomText(rng, 0, 4) + query + RandomText(rng, 0, 4);
            }
            else
            {
                name = RandomText(rng, 0, 12);
                query = RandomText(rng, 0, 5);
            }

            byte[] nameUtf8 = Encoding.UTF8.GetBytes(name);
            byte[] queryUtf8 = Encoding.UTF8.GetBytes(query);
            ulong nameMaskChar = NameMask.Compute(name.AsSpan());
            ulong nameMaskUtf8 = NameMask.Compute(nameUtf8);
            ulong queryMaskChar = NameMask.ComputeQuery(query.AsSpan());
            ulong queryMaskUtf8 = NameMask.ComputeQuery(queryUtf8);

            Assert.Equal(nameMaskChar, nameMaskUtf8);
            Assert.Equal(queryMaskChar, queryMaskUtf8);
            Assert.Equal(0UL, nameMaskUtf8 & ~NameMask.AllDefinedBitsMask);
            Assert.Equal(0UL, queryMaskUtf8 & ~NameMask.AllDefinedBitsMask);

            if (name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                positives++;
                Assert.True(
                    NameMask.CouldMatch(queryMaskChar, nameMaskChar),
                    $"False negative for name='{name}' query='{query}' name=0x{nameMaskChar:X} query=0x{queryMaskChar:X}");
                Assert.True(NameMask.CouldMatch(queryMaskUtf8, nameMaskUtf8));
            }
        }

        Assert.True(positives > iterations / 2, $"Expected mostly positive probes, got {positives}.");
    }

    // ------------------------------------------------------------ NameMatcher

    [Fact]
    public void NameMatcher_SubstringParity_WithIndexOfOrdinalIgnoreCase()
    {
        string longAscii = new string('a', 700) + "Needle" + new string('b', 700);
        string longUnicode = string.Concat(Enumerable.Repeat("中文é", 200)) + "Needle";
        string[] names =
        [
            "",
            "a",
            "A",
            "abc.txt",
            "ABC.TXT",
            "café.txt",
            "CAFÉ.TXT",
            "cafe.txt",
            "中文文档.docx",
            "日本語ファイル.txt",
            "straße",
            "STRASSE",
            "Σίσυφος",
            "😀notes😀",
            "ſpecial",
            "Kelvin",
            "İstanbul",
            "a_b-c.d e",
            longAscii,
            longUnicode,
            new string('é', 400) + "X",
            new string('x', 511) + "é" + new string('y', 511),
        ];
        string[] terms =
        [
            "", "a", "A", "ab", "ABC", "txt", ".TXT", "é", "É", "e", "中", "中文", "😀",
            "ß", "ẞ", "Σ", "σ", "ς", "ſ", "s", "S", "K", "k", "K", "İ", "i", "ı",
            ".", "-", "_", " ", "a_b", "Needle", "needle", "NEEDLE", "longmissing",
            "あ", "文", "docx", "special", "elvin", "istanbul",
        ];

        foreach (string name in names)
        {
            foreach (string term in terms)
                AssertSubstringParity(name, term);
        }

        // Random ASCII parity plus long-name pool paths.
        var rng = new Random(424242);
        const string asciiAlphabet = "abcxyzABCXYZ019._- ";
        for (int i = 0; i < 80; i++)
        {
            string name = RandomAscii(rng, 0, 45, asciiAlphabet);
            for (int j = 0; j < 30; j++)
            {
                string term;
                if (j % 3 == 0 && name.Length > 0)
                {
                    int start = rng.Next(name.Length);
                    int length = rng.Next(0, name.Length - start + 1);
                    term = name.Substring(start, length);
                    if ((j & 1) != 0) term = term.ToUpperInvariant();
                }
                else
                {
                    term = RandomAscii(rng, 0, 6, asciiAlphabet);
                }
                AssertSubstringParity(name, term);
            }
        }

        // Long ASCII name (> stack threshold) with match near the end.
        AssertSubstringParity(new string('Q', 700) + "target" + new string('q', 700), "TARGET");
        AssertSubstringParity(new string('Z', 700) + "target", "missing");
        // Long non-ASCII name with match near the end.
        AssertSubstringParity(string.Concat(Enumerable.Repeat("é", 400)) + "TARGET", "tArGeT");
    }

    [Fact]
    public void NameMatcher_MultiTermParity_AndScoring()
    {
        var cases = new (string Name, string[] Terms)[]
        {
            ("foo bar", ["foo", "bar"]),
            ("foo bar", ["FOO", "BAR"]),
            ("foo-bar", ["foo", "bar"]),
            ("xfoo bar", ["foo", "bar"]),
            ("foo bar extra", ["foo", "bar"]),
            ("foo", ["foo", "bar"]),
            ("", [""]),
            ("x", [""]),
            ("foo", ["foo", ""]),
            ("foo bar", ["foo bar", "bar"]),
            ("café 中文.txt", ["café", "中文"]),
            ("CAFÉ 中文.txt", ["café", "中文"]),
            ("日本語ファイル", ["日本語", "ファイル"]),
            ("a", ["a", "a", "a"]),
            ("a a a", ["a", "a", "a"]),
        };

        foreach (var (name, terms) in cases)
            AssertMultiTermParity(name, terms);

        // Empty term array: all terms trivially present, score 0.
        Assert.Equal(0, NameMatcher.ScoreMultiple("anything".AsSpan(), ReadOnlySpan<string>.Empty));
        Assert.Equal(0, NameMatcher.ScoreMultipleUtf8(Encoding.UTF8.GetBytes("anything"), ReadOnlySpan<string>.Empty));
        Assert.True(NameMatcher.ContainsAll("anything".AsSpan(), ReadOnlySpan<string>.Empty));
        Assert.True(NameMatcher.ContainsAllUtf8(Encoding.UTF8.GetBytes("anything"), ReadOnlySpan<string>.Empty));

        var rng = new Random(77);
        string[] wordPool = ["a", "B", "c", "foo", "bar", "é", "中", "txt", "x-y", "_"];
        for (int i = 0; i < 300; i++)
        {
            int termCount = rng.Next(1, 5);
            var terms = new string[termCount];
            for (int t = 0; t < termCount; t++)
                terms[t] = wordPool[rng.Next(wordPool.Length)];

            string name;
            if (i % 3 == 0)
                name = string.Join(' ', terms);
            else if (i % 3 == 1)
                name = terms[0] + "_" + RandomAscii(rng, 0, 8, "abcXYZ09") + "_" + string.Join(' ', terms);
            else
                name = RandomAscii(rng, 0, 12, "abcXYZ09 -_.") + (rng.Next(2) == 0 ? "é" : "");

            AssertMultiTermParity(name, terms);
        }
    }

    [Fact]
    public void NameMatcher_SubsequenceFuzzyHelper_IsDeterministic()
    {
        Assert.True(NameMatcher.TryScoreSubsequence("abc".AsSpan(), "abc".AsSpan(), out int exact));
        Assert.Equal(0, exact);
        Assert.True(NameMatcher.TryScoreSubsequence("xabc".AsSpan(), "abc".AsSpan(), out int later));
        Assert.True(later > exact);
        Assert.True(NameMatcher.TryScoreSubsequence("a_b_c".AsSpan(), "abc".AsSpan(), out int gaps));
        Assert.True(gaps > exact);
        Assert.True(NameMatcher.TryScoreSubsequence("ABC".AsSpan(), "abc".AsSpan(), out int folded));
        Assert.Equal(0, folded);
        Assert.False(NameMatcher.TryScoreSubsequence("acb".AsSpan(), "abc".AsSpan(), out int miss));
        Assert.Equal(-1, miss);
        Assert.True(NameMatcher.TryScoreSubsequence("anything".AsSpan(), "".AsSpan(), out int empty));
        Assert.Equal(0, empty);

        Assert.True(NameMatcher.TryScoreSubsequenceUtf8(Encoding.UTF8.GetBytes("x中文文档"), "中文".AsSpan(), out int utf8Score));
        Assert.True(utf8Score >= 0);
        Assert.False(NameMatcher.TryScoreSubsequenceUtf8(Encoding.UTF8.GetBytes("abc"), "acb".AsSpan(), out int utf8Miss));
        Assert.Equal(-1, utf8Miss);

        // Determinism.
        for (int i = 0; i < 5; i++)
        {
            Assert.True(NameMatcher.TryScoreSubsequence("a_b_c_d".AsSpan(), "abcd".AsSpan(), out int first));
            Assert.True(NameMatcher.TryScoreSubsequence("a_b_c_d".AsSpan(), "abcd".AsSpan(), out int second));
            Assert.Equal(first, second);
        }
    }

    // ------------------------------------------------------------------ TopK

    [Fact]
    public void TopK_MatchesSequentialFullSort_WithManyTies_AndVariousK()
    {
        var rng = new Random(1234);
        IComparer<TestCandidate>[] comparers =
        [
            ScoreOnlyComparer.Instance,
            ScoreThenIdComparer.Instance,
        ];
        int[] counts = [0, 1, 37, 500];
        int[] ks = [0, 1, 2, 7, 500, 1000];
        int[] chunkSizes = [1, 7, ParallelTopK.DefaultChunkSize];

        foreach (int count in counts)
        {
            var all = new TestCandidate[count];
            for (int i = 0; i < count; i++)
                all[i] = new TestCandidate(rng.Next(0, 5), i);

            foreach (IComparer<TestCandidate> comparer in comparers)
            {
                foreach (int k in ks)
                {
                    TestCandidate[] expected = ReferenceTopK(all, k, comparer);

                    // Direct collector.
                    using (var collector = new TopKCollector<TestCandidate>(k, comparer))
                    {
                        for (int i = 0; i < count; i++)
                            collector.Consider(in all[i]);
                        Assert.Equal(expected, collector.ToArraySorted());
                    }

                    // Sequential scanner parity.
                    var seq = SequentialTopK.Scan(
                        count, k, comparer,
                        (int i, out TestCandidate candidate) =>
                        {
                            candidate = all[i];
                            return true;
                        });
                    Assert.Equal(expected, seq.Items);
                    Assert.Equal(k <= 0 || count <= 0 ? 0 : count, seq.MatchedCount);

                    // Parallel scanner parity across chunk boundaries.
                    foreach (int chunkSize in chunkSizes)
                    {
                        var par = ParallelTopK.Scan(
                            count, k, comparer,
                            (int i, out TestCandidate candidate) =>
                            {
                                candidate = all[i];
                                return true;
                            },
                            chunkSize);
                        Assert.Equal(expected, par.Items);
                        Assert.Equal(seq.MatchedCount, par.MatchedCount);
                    }
                }
            }
        }
    }

    [Fact]
    public void TopK_FilteredMatchesAndDeterminism()
    {
        var rng = new Random(99);
        const int count = 2000;
        var all = new TestCandidate[count];
        for (int i = 0; i < count; i++)
            all[i] = new TestCandidate(rng.Next(0, 3), i);

        bool IsMatch(int i) => (i % 3) != 0;
        var filtered = all.Where((c, i) => IsMatch(i)).ToArray();
        TestCandidate[] expected = ReferenceTopK(filtered, 25, ScoreOnlyComparer.Instance);

        TopKScanner<TestCandidate> scanner = (int i, out TestCandidate candidate) =>
        {
            candidate = all[i];
            return IsMatch(i);
        };

        var seq = SequentialTopK.Scan(count, 25, ScoreOnlyComparer.Instance, scanner);
        Assert.Equal(expected, seq.Items);
        Assert.Equal(filtered.Length, seq.MatchedCount);

        var par1 = ParallelTopK.Scan(count, 25, ScoreOnlyComparer.Instance, scanner, 13);
        var par2 = ParallelTopK.Scan(count, 25, ScoreOnlyComparer.Instance, scanner, 13);
        var par3 = ParallelTopK.Scan(count, 25, ScoreOnlyComparer.Instance, scanner, 333);
        Assert.Equal(expected, par1.Items);
        Assert.Equal(par1.Items, par2.Items);
        Assert.Equal(par1.Items, par3.Items);
        Assert.Equal(seq.MatchedCount, par1.MatchedCount);
        Assert.Equal(seq.MatchedCount, par3.MatchedCount);
    }

    [Fact]
    public void TopK_HonorsCancellation()
    {
        const int count = 100_000;

        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => SequentialTopK.Scan(
                count, 5, ScoreOnlyComparer.Instance,
                (int i, out TestCandidate candidate) => { candidate = default; return false; },
                cts.Token));
            Assert.ThrowsAny<OperationCanceledException>(() => ParallelTopK.Scan(
                count, 5, ScoreOnlyComparer.Instance,
                (int i, out TestCandidate candidate) => { candidate = default; return false; },
                4096, cts.Token));
        }

        using (var cts = new CancellationTokenSource())
        {
            int seen = 0;
            Assert.ThrowsAny<OperationCanceledException>(() => SequentialTopK.Scan(
                count, 5, ScoreOnlyComparer.Instance,
                (int i, out TestCandidate candidate) =>
                {
                    candidate = new TestCandidate(i & 7, i);
                    if (++seen == 4096) cts.Cancel();
                    return true;
                },
                cts.Token));
        }

        using (var cts = new CancellationTokenSource())
        {
            int seen = 0;
            Exception? caught = Record.Exception(() => ParallelTopK.Scan(
                count, 5, ScoreOnlyComparer.Instance,
                (int i, out TestCandidate candidate) =>
                {
                    candidate = new TestCandidate(i & 7, i);
                    if (Interlocked.Increment(ref seen) == 4096) cts.Cancel();
                    return true;
                },
                4096, cts.Token));
            Assert.IsAssignableFrom<OperationCanceledException>(caught);
        }
    }

    [Fact]
    public void ParallelRanges_ForEachChunk_CoversEveryIndexOnce_AndHonorsCancellation()
    {
        const int count = 1003;
        var hits = new int[count];
        ParallelRanges.ForEachChunk(count, 37, (start, end) =>
        {
            for (int i = start; i < end; i++)
                Interlocked.Increment(ref hits[i]);
        });
        Assert.All(hits, h => Assert.Equal(1, h));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ParallelRanges.ForEachChunk(count, 37, (_, _) => { }, cts.Token));
    }

    // --------------------------------------------------------- UTF-8 smoke bench

    [Fact]
    public void ParallelTopK_MaskedUtf8Pool_MatchesSequential_PerformanceSmoke()
    {
        const int count = 100_000;
        const string term = "kind_7";
        var offsets = new int[count + 1];
        var masks = new ulong[count];
        var pool = new List<byte>(count * 24);
        string[] extensions = ["txt", "md", "cs", "json", "png"];
        for (int i = 0; i < count; i++)
        {
            string name = $"project_{i:D6}_kind_{i % 13}.{extensions[i % extensions.Length]}";
            byte[] bytes = Encoding.UTF8.GetBytes(name);
            pool.AddRange(bytes);
            offsets[i + 1] = pool.Count;
            masks[i] = NameMask.Compute(bytes);
        }
        byte[] utf8Pool = pool.ToArray();
        ulong queryMask = NameMask.ComputeQuery(term);

        var scanner = new Utf8NameScanner(utf8Pool, offsets, masks, term, queryMask);

        var sw = Stopwatch.StartNew();
        var seq = SequentialTopK.Scan<TestCandidate, Utf8NameScanner>(count, 25, ScoreThenIdComparer.Instance, scanner);
        sw.Stop();
        double seqMs = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        var par = ParallelTopK.Scan<TestCandidate, Utf8NameScanner>(count, 25, ScoreThenIdComparer.Instance, scanner, 16_384);
        sw.Stop();
        double parMs = sw.Elapsed.TotalMilliseconds;

        _output.WriteLine($"masked UTF-8 scan: count={count}, hits={seq.MatchedCount}, seq={seqMs:F2} ms, parallel={parMs:F2} ms");

        Assert.True(seq.MatchedCount > 7000, $"Expected many hits, got {seq.MatchedCount}.");
        Assert.Equal(seq.MatchedCount, par.MatchedCount);
        Assert.Equal(seq.Items, par.Items);
        Assert.NotEmpty(par.Items);
        Assert.All(par.Items, candidate =>
        {
            int start = offsets[candidate.Id];
            int length = offsets[candidate.Id + 1] - start;
            Assert.Equal(2, NameMatcher.ScoreSingleUtf8(utf8Pool.AsSpan(start, length), term.AsSpan()));
        });

        // Also verify the mask prefilter rejected a definitely impossible query without scanning names.
        ulong impossible = NameMask.ComputeQuery("zzz");
        int survivors = 0;
        for (int i = 0; i < count; i++)
            if (NameMask.CouldMatch(impossible, masks[i])) survivors++;
        Assert.Equal(0, survivors);
    }

    // ---------------------------------------------------------------- helpers

    static readonly string[] RandomSymbols =
    [
        "a", "b", "c", "x", "y", "z", "A", "B", "C", "X", "Y", "Z",
        "0", "1", "2", "9", ".", "-", "_", " ", "/", "(", ")",
        "é", "É", "ß", "ẞ", "Σ", "σ", "ς", "İ", "ı", "ſ", "K",
        "中", "文", "日", "😀", "µ", "Ω", "ω",
    ];

    static string RandomText(Random rng, int minSymbols, int maxSymbols)
    {
        int length = rng.Next(minSymbols, maxSymbols + 1);
        if (length == 0) return "";
        var builder = new StringBuilder(length * 2);
        for (int i = 0; i < length; i++)
            builder.Append(RandomSymbols[rng.Next(RandomSymbols.Length)]);
        return builder.ToString();
    }

    static string RandomAscii(Random rng, int minLength, int maxLength, string alphabet)
    {
        int length = rng.Next(minLength, maxLength + 1);
        if (length == 0) return "";
        var chars = new char[length];
        for (int i = 0; i < length; i++)
            chars[i] = alphabet[rng.Next(alphabet.Length)];
        return new string(chars);
    }

    static void AssertSubstringParity(string name, string term)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        int expected = name.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        int expectedScore = expected < 0 ? -1 : expected == 0 ? (name.Length == term.Length ? 0 : 1) : 2;

        Assert.True(
            expected == NameMatcher.IndexOf(name.AsSpan(), term.AsSpan()),
            $"char IndexOf mismatch name='{name}' term='{term}' expected={expected}");
        int actualUtf8 = NameMatcher.IndexOfUtf8(utf8, term.AsSpan());
        Assert.True(
            expected == actualUtf8,
            $"utf8 IndexOf mismatch name='{name}' term='{term}' expected={expected} actual={actualUtf8}");
        Assert.Equal(expected >= 0, NameMatcher.Contains(name.AsSpan(), term.AsSpan()));
        Assert.Equal(expected >= 0, NameMatcher.ContainsUtf8(utf8, term.AsSpan()));
        int score = NameMatcher.ScoreSingle(name.AsSpan(), term.AsSpan());
        Assert.True(expectedScore == score, $"char score mismatch name='{name}' term='{term}' expected={expectedScore} actual={score}");
        int utf8Score = NameMatcher.ScoreSingleUtf8(utf8, term.AsSpan());
        Assert.True(expectedScore == utf8Score, $"utf8 score mismatch name='{name}' term='{term}' expected={expectedScore} actual={utf8Score}");
    }

    static int ReferenceMultiScore(string name, string[] terms)
    {
        if (terms.Length == 0) return 0;
        foreach (string term in terms)
        {
            if (name.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0)
                return -1;
        }
        string joined = string.Join(' ', terms);
        if (name.Equals(joined, StringComparison.OrdinalIgnoreCase)) return 0;
        return name.StartsWith(terms[0], StringComparison.OrdinalIgnoreCase) ? 1 : 2;
    }

    static void AssertMultiTermParity(string name, string[] terms)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(name);
        int expected = ReferenceMultiScore(name, terms);
        int charScore = NameMatcher.ScoreMultiple(name.AsSpan(), terms.AsSpan());
        Assert.True(expected == charScore, $"char multi score mismatch name='{name}' terms=[{string.Join(',', terms)}] expected={expected} actual={charScore}");
        int utf8Score = NameMatcher.ScoreMultipleUtf8(utf8, terms.AsSpan());
        Assert.True(expected == utf8Score, $"utf8 multi score mismatch name='{name}' terms=[{string.Join(',', terms)}] expected={expected} actual={utf8Score}");
        Assert.Equal(expected >= 0, NameMatcher.ContainsAll(name.AsSpan(), terms.AsSpan()));
        Assert.Equal(expected >= 0, NameMatcher.ContainsAllUtf8(utf8, terms.AsSpan()));
    }

    static TestCandidate[] ReferenceTopK(TestCandidate[] all, int k, IComparer<TestCandidate> comparer)
    {
        if (k <= 0 || all.Length == 0) return [];
        var indexed = new List<(TestCandidate Candidate, int Index)>(all.Length);
        for (int i = 0; i < all.Length; i++)
            indexed.Add((all[i], i));
        indexed.Sort((a, b) =>
        {
            int c = comparer.Compare(a.Candidate, b.Candidate);
            return c != 0 ? c : a.Index.CompareTo(b.Index);
        });
        int take = Math.Min(k, indexed.Count);
        var result = new TestCandidate[take];
        for (int i = 0; i < take; i++) result[i] = indexed[i].Candidate;
        return result;
    }

    readonly record struct TestCandidate(int Score, int Id);

    sealed class ScoreOnlyComparer : IComparer<TestCandidate>
    {
        public static readonly ScoreOnlyComparer Instance = new();
        public int Compare(TestCandidate x, TestCandidate y) => x.Score.CompareTo(y.Score);
    }

    sealed class ScoreThenIdComparer : IComparer<TestCandidate>
    {
        public static readonly ScoreThenIdComparer Instance = new();
        public int Compare(TestCandidate x, TestCandidate y)
        {
            int c = x.Score.CompareTo(y.Score);
            return c != 0 ? c : x.Id.CompareTo(y.Id);
        }
    }

    readonly struct Utf8NameScanner : ITopKScanner<TestCandidate>
    {
        readonly byte[] _pool;
        readonly int[] _offsets;
        readonly ulong[] _masks;
        readonly string _term;
        readonly ulong _queryMask;

        public Utf8NameScanner(byte[] pool, int[] offsets, ulong[] masks, string term, ulong queryMask)
        {
            _pool = pool;
            _offsets = offsets;
            _masks = masks;
            _term = term;
            _queryMask = queryMask;
        }

        public bool TryGet(int index, out TestCandidate candidate)
        {
            if (!NameMask.CouldMatch(_queryMask, _masks[index]))
            {
                candidate = default;
                return false;
            }
            int start = _offsets[index];
            int length = _offsets[index + 1] - start;
            int score = NameMatcher.ScoreSingleUtf8(_pool.AsSpan(start, length), _term.AsSpan());
            if (score < 0)
            {
                candidate = default;
                return false;
            }
            candidate = new TestCandidate(score, index);
            return true;
        }
    }
}
