using System.Globalization;
using System.Text;

namespace Awaf.Core;

/// <summary>UI language. Chinese source text is the lookup key; English translations live in the embedded table.</summary>
public enum AppLanguage
{
    ZhHans = 0,
    English = 1,
}

/// <summary>Lightweight AOT-friendly localizer shared by Core and App.</summary>
public static partial class Loc
{
    static AppLanguage s_current = AppLanguage.ZhHans;

    // App wires this to a reactive state so every component that calls Loc.T during Build subscribes to changes.
    public static Func<AppLanguage>? CurrentProvider { get; set; }

    /// <summary>When true, the "auto" setting follows the Windows display language (enabled by the desktop entry point).</summary>
    public static bool AutoDetectEnabled { get; set; }

    public static AppLanguage FallbackCurrent => s_current;

    public static AppLanguage Current => CurrentProvider is { } provider ? provider() : s_current;

    public static void SetLanguage(AppLanguage language) => s_current = language;

    static readonly object s_lock = new();
    static Dictionary<string, string>? s_map;
    static List<TemplateEntry>? s_templates;
    static readonly Dictionary<string, string> s_dynamicCache = new(StringComparer.Ordinal);
    const int DynamicCacheLimit = 2048;

    sealed class TemplateEntry
    {
        public required string[] Literals;
        public required int[] Holes;
        public required string Translation;
        public required int LiteralScore;
    }

    public static string NormalizeLanguageSetting(string? value) => (value ?? "").Trim().ToLowerInvariant() switch
    {
        "zh" or "zh-cn" or "zh-hans" or "chinese" => "zh",
        "en" or "en-us" or "english" => "en",
        _ => "auto",
    };

    public static AppLanguage DetectSystemLanguage()
    {
        CultureInfo culture = CultureInfo.CurrentUICulture;
        if (string.IsNullOrEmpty(culture.Name)) culture = CultureInfo.InstalledUICulture;
        return culture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? AppLanguage.ZhHans
            : AppLanguage.English;
    }

    public static AppLanguage ResolveLanguage(string? setting) => NormalizeLanguageSetting(setting) switch
    {
        "zh" => AppLanguage.ZhHans,
        "en" => AppLanguage.English,
        _ => AutoDetectEnabled ? DetectSystemLanguage() : AppLanguage.ZhHans,
    };

    static bool HasCjk(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c >= '\u3400' && c <= '\u9fff') return true;
        }
        return false;
    }

    static string Unescape(string value)
    {
        if (value.IndexOf('\\') < 0) return value;
        var sb = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' && i + 1 < value.Length)
            {
                char n = value[++i];
                sb.Append(n switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    '\\' => '\\',
                    _ => n,
                });
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    static void ParseTemplateKey(string key, out string[] literals, out int[] holes)
    {
        var lits = new List<string>();
        var holeList = new List<int>();
        var sb = new StringBuilder();
        for (int i = 0; i < key.Length; i++)
        {
            if (key[i] == '{')
            {
                int j = i + 1;
                while (j < key.Length && char.IsAsciiDigit(key[j])) j++;
                if (j > i + 1 && j < key.Length && key[j] == '}')
                {
                    lits.Add(sb.ToString());
                    sb.Clear();
                    holeList.Add(int.Parse(key.AsSpan(i + 1, j - i - 1), CultureInfo.InvariantCulture));
                    i = j;
                    continue;
                }
            }
            sb.Append(key[i]);
        }
        lits.Add(sb.ToString());
        literals = [.. lits];
        holes = [.. holeList];
    }

    static void EnsureLoaded()
    {
        if (s_map is not null) return;
        lock (s_lock)
        {
            if (s_map is not null) return;
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var templates = new List<TemplateEntry>();
            try
            {
                using Stream? stream = typeof(Loc).Assembly.GetManifestResourceStream("Awaf.Core.Localization.En.tsv");
                if (stream is not null)
                {
                    using var reader = new StreamReader(stream, new UTF8Encoding(false));
                    string? line;
                    while ((line = reader.ReadLine()) is not null)
                    {
                        if (line.Length == 0) continue;
                        int tab = line.IndexOf('\t');
                        if (tab <= 0) continue;
                        string key = Unescape(line[..tab]);
                        string en = Unescape(line[(tab + 1)..]);
                        if (en.Length == 0) continue;
                        map[key] = en;
                        if (key.IndexOf('{') >= 0)
                        {
                            ParseTemplateKey(key, out var literals, out var holes);
                            if (holes.Length > 0)
                            {
                                int score = 0;
                                foreach (string lit in literals) score += lit.Length;
                                templates.Add(new TemplateEntry { Literals = literals, Holes = holes, Translation = en, LiteralScore = score });
                            }
                        }
                    }
                }
            }
            catch
            {
                // Missing/corrupt table falls back to source Chinese text.
            }
            templates.Sort((a, b) => b.LiteralScore.CompareTo(a.LiteralScore));
            s_templates = templates;
            s_map = map;
        }
    }

    static bool TryMatchTemplate(TemplateEntry t, string input, out string result)
    {
        result = "";
        var lits = t.Literals;
        if (!input.StartsWith(lits[0], StringComparison.Ordinal)) return false;
        int pos = lits[0].Length;
        int tailLen = lits[^1].Length;
        if (input.Length < pos + tailLen) return false;
        var captures = new Dictionary<int, string>(t.Holes.Length);
        for (int i = 1; i < lits.Length - 1; i++)
        {
            int idx = lits[i].Length == 0 ? pos : input.IndexOf(lits[i], pos, StringComparison.Ordinal);
            if (idx < 0 || idx < pos) return false;
            captures[t.Holes[i - 1]] = input[pos..idx];
            pos = idx + lits[i].Length;
        }
        int end = input.Length - tailLen;
        if (end < pos) return false;
        if (!input.EndsWith(lits[^1], StringComparison.Ordinal)) return false;
        captures[t.Holes[^1]] = input[pos..end];

        var sb = new StringBuilder(t.Translation.Length + 16);
        string en = t.Translation;
        for (int i = 0; i < en.Length; i++)
        {
            if (en[i] == '{')
            {
                int j = i + 1;
                while (j < en.Length && char.IsAsciiDigit(en[j])) j++;
                if (j > i + 1 && j < en.Length && en[j] == '}')
                {
                    int idx = int.Parse(en.AsSpan(i + 1, j - i - 1), CultureInfo.InvariantCulture);
                    if (captures.TryGetValue(idx, out string? val)) sb.Append(val);
                    else sb.Append(en, i, j - i + 1);
                    i = j;
                    continue;
                }
            }
            sb.Append(en[i]);
        }
        result = sb.ToString();
        return true;
    }

    static string TranslateEnglish(string zh)
    {
        EnsureLoaded();
        if (s_map!.TryGetValue(zh, out string? exact)) return exact;
        if (s_dynamicCache.TryGetValue(zh, out string? cached)) return cached;
        if (s_templates is not null)
        {
            foreach (var t in s_templates)
            {
                if (TryMatchTemplate(t, zh, out string result))
                {
                    if (s_dynamicCache.Count < DynamicCacheLimit) s_dynamicCache[zh] = result;
                    return result;
                }
            }
        }
        return zh;
    }

    public static string T(string? zh)
    {
        if (string.IsNullOrEmpty(zh)) return zh ?? "";
        if (Current == AppLanguage.ZhHans || !HasCjk(zh)) return zh;
        return TranslateEnglish(zh);
    }

    public static string F(string? zhTemplate, params object?[] args)
    {
        string format = T(zhTemplate);
        return args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
    }
}
