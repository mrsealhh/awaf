using System.Globalization;

namespace Awaf.Core;

/// <summary>Configuration for the isolated filename-index worker and the in-process engine.</summary>
public sealed class IndexWorkerOptions
{
    public const int ProtocolVersion = 1;
    public const int DefaultMaxCachedRoots = 4;
    // Aligned with FilenameIndex.DefaultMaxEntries: measured full local drives estimate ~288-309 MB each
    // (C:\ 1.44M entries / F:\ 1.83M entries), so 1 GiB keeps multiple full drives cached at once (all fixed
    // drives on a typical machine fit) while staying bounded. Lowering to 512 MiB would evict between quick
    // searches spanning drives; EstimatedMemoryBytes includes SearchCacheBytes.
    public const long DefaultMaxCachedBytes = 1L * 1024 * 1024 * 1024;
    public const int DefaultIdleTrimSeconds = 60;
    public const int DefaultWatchDebounceMs = 250;

    public string IndexDirectory { get; set; } = FilenameIndex.DefaultDirectory;
    public TimeSpan Ttl { get; set; } = FilenameIndex.DefaultTtl;
    public int MaxEntries { get; set; } = FilenameIndex.DefaultMaxEntries;
    public int MaxDirectories { get; set; } = FilenameIndex.DefaultMaxDirectories;
    public int MaxDepth { get; set; } = FilenameIndex.DefaultMaxDepth;
    public int MaxCachedRoots { get; set; } = DefaultMaxCachedRoots;
    public long MaxCachedBytes { get; set; } = DefaultMaxCachedBytes;
    public TimeSpan IdleTrim { get; set; } = TimeSpan.FromSeconds(DefaultIdleTrimSeconds);
    public bool EnableWatchers { get; set; } = true;
    public int WatchDebounceMs { get; set; } = DefaultWatchDebounceMs;
    public bool EnableUsn { get; set; } = true;

    public IndexWorkerOptions Clone() => new()
    {
        IndexDirectory = IndexDirectory,
        Ttl = Ttl,
        MaxEntries = MaxEntries,
        MaxDirectories = MaxDirectories,
        MaxDepth = MaxDepth,
        MaxCachedRoots = MaxCachedRoots,
        MaxCachedBytes = MaxCachedBytes,
        IdleTrim = IdleTrim,
        EnableWatchers = EnableWatchers,
        WatchDebounceMs = WatchDebounceMs,
        EnableUsn = EnableUsn,
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(IndexDirectory)) throw new ArgumentException("IndexDirectory cannot be empty.", nameof(IndexDirectory));
        if (Ttl < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Ttl));
        if (MaxEntries < 1) throw new ArgumentOutOfRangeException(nameof(MaxEntries));
        if (MaxDirectories < 1) throw new ArgumentOutOfRangeException(nameof(MaxDirectories));
        if (MaxDepth < 0) throw new ArgumentOutOfRangeException(nameof(MaxDepth));
        if (MaxCachedRoots < 1) throw new ArgumentOutOfRangeException(nameof(MaxCachedRoots));
        if (MaxCachedBytes < 1) throw new ArgumentOutOfRangeException(nameof(MaxCachedBytes));
        if (IdleTrim < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(IdleTrim));
        if (WatchDebounceMs < 10) throw new ArgumentOutOfRangeException(nameof(WatchDebounceMs));
    }

    /// <summary>Builds the command line for a worker process (including the leading <c>--index-worker</c> switch).</summary>
    public string[] ToCommandLineArguments()
    {
        var args = new List<string>
        {
            "--index-worker",
            "--index-dir", IndexDirectory,
            "--ttl-seconds", Ttl.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
            "--max-entries", MaxEntries.ToString(CultureInfo.InvariantCulture),
            "--max-directories", MaxDirectories.ToString(CultureInfo.InvariantCulture),
            "--max-depth", MaxDepth.ToString(CultureInfo.InvariantCulture),
            "--max-cached-roots", MaxCachedRoots.ToString(CultureInfo.InvariantCulture),
            "--max-cached-bytes", MaxCachedBytes.ToString(CultureInfo.InvariantCulture),
            "--idle-trim-seconds", IdleTrim.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture),
            "--watch-debounce-ms", WatchDebounceMs.ToString(CultureInfo.InvariantCulture),
        };
        if (!EnableWatchers) args.Add("--no-watch");
        if (!EnableUsn) args.Add("--no-usn");
        return [.. args];
    }

    /// <summary>Help text for <c>Awaf.exe --index-worker --help</c>.</summary>
    public static string UsageText =>
        Awaf.Core.Loc.T("""
        用法：
          Awaf.exe --index-worker [options]

        启动后台文件名索引工作进程，通过标准输入/输出按行交换 JSON（UTF-8 无 BOM），不打开窗口、不监听端口。
        操作：ping、status、search、refresh、trim、shutdown。

        选项：
          --index-dir <dir>             索引持久化目录（默认 %LOCALAPPDATA%\Awaf\index）
          --ttl-seconds <n>             索引新鲜度阈值（秒，默认 600；过期索引立即返回并后台刷新）
          --max-entries <n>             条目上限（默认 2500000）
          --max-directories <n>         目录上限（默认 500000）
          --max-depth <n>               最大递归深度（默认 64）
          --max-cached-roots <n>        内存中最多保留的根索引数（默认 4）
          --max-cached-bytes <n>        内存中根索引字节上限（默认 1073741824）
          --idle-trim-seconds <n>       空闲回收秒数（0 禁用，默认 60）
          --watch-debounce-ms <n>       FileSystemWatcher 增量合并延迟（毫秒，默认 250）
          --no-watch                    禁用 FileSystemWatcher 增量刷新
          --no-usn                      禁用 NTFS USN/MFT 快速索引，改用常规目录扫描
          -h, --help                    显示此帮助
        """);

    /// <summary>
    /// Parses worker arguments (without the leading <c>--index-worker</c>). Returns false with an error message for
    /// invalid input; <paramref name="help"/> is true for <c>-h</c>/<c>--help</c>.
    /// </summary>
    public static bool TryParseCommandLine(IReadOnlyList<string> args, out IndexWorkerOptions options, out bool help, out string error)
    {
        options = new IndexWorkerOptions();
        help = false;
        error = "";
        for (int i = 0; i < args.Count; i++)
        {
            string raw = args[i];
            if (raw is "-h" or "--help")
            {
                help = true;
                return true;
            }
            string name = raw;
            string? inlineValue = null;
            int equals = raw.IndexOf('=');
            if (equals > 0 && raw.StartsWith("--", StringComparison.Ordinal))
            {
                name = raw[..equals];
                inlineValue = raw[(equals + 1)..];
            }

            string? NextValue()
            {
                if (inlineValue is not null) return inlineValue;
                if (i + 1 >= args.Count) return null;
                return args[++i];
            }

            switch (name.ToLowerInvariant())
            {
                case "--no-watch":
                    options.EnableWatchers = false;
                    break;
                case "--no-usn":
                    options.EnableUsn = false;
                    break;
                case "--index-dir":
                {
                    string? value = NextValue();
                    if (string.IsNullOrWhiteSpace(value)) { error = Awaf.Core.Loc.T("--index-dir 需要一个目录路径。"); return false; }
                    options.IndexDirectory = value!;
                    break;
                }
                case "--ttl-seconds":
                {
                    if (!TryParseDouble(NextValue(), out double seconds) || seconds < 0) { error = Awaf.Core.Loc.T("--ttl-seconds 需要非负数值。"); return false; }
                    options.Ttl = TimeSpan.FromSeconds(seconds);
                    break;
                }
                case "--max-entries":
                {
                    if (!TryParseInt(NextValue(), out int value) || value < 1) { error = Awaf.Core.Loc.T("--max-entries 需要正整数。"); return false; }
                    options.MaxEntries = value;
                    break;
                }
                case "--max-directories":
                {
                    if (!TryParseInt(NextValue(), out int value) || value < 1) { error = Awaf.Core.Loc.T("--max-directories 需要正整数。"); return false; }
                    options.MaxDirectories = value;
                    break;
                }
                case "--max-depth":
                {
                    if (!TryParseInt(NextValue(), out int value) || value < 0) { error = Awaf.Core.Loc.T("--max-depth 需要非负整数。"); return false; }
                    options.MaxDepth = value;
                    break;
                }
                case "--max-cached-roots":
                {
                    if (!TryParseInt(NextValue(), out int value) || value < 1) { error = Awaf.Core.Loc.T("--max-cached-roots 需要正整数。"); return false; }
                    options.MaxCachedRoots = value;
                    break;
                }
                case "--max-cached-bytes":
                {
                    if (!long.TryParse(NextValue(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) || value < 1) { error = Awaf.Core.Loc.T("--max-cached-bytes 需要正整数。"); return false; }
                    options.MaxCachedBytes = value;
                    break;
                }
                case "--idle-trim-seconds":
                {
                    if (!TryParseDouble(NextValue(), out double seconds) || seconds < 0) { error = Awaf.Core.Loc.T("--idle-trim-seconds 需要非负数值。"); return false; }
                    options.IdleTrim = TimeSpan.FromSeconds(seconds);
                    break;
                }
                case "--watch-debounce-ms":
                {
                    if (!TryParseInt(NextValue(), out int value) || value < 10) { error = Awaf.Core.Loc.T("--watch-debounce-ms 需要不小于 10 的整数。"); return false; }
                    options.WatchDebounceMs = value;
                    break;
                }
                default:
                    error = Awaf.Core.Loc.T($"未知参数：{raw}");
                    return false;
            }
        }
        try
        {
            options.Validate();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            error = ex.Message;
            return false;
        }
    }

    static bool TryParseInt(string? text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    static bool TryParseDouble(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !double.IsNaN(value) && !double.IsInfinity(value);
}

/// <summary>Snapshot of one root's index state in the worker.</summary>
public sealed record IndexRootState(
    string Root,
    string State,
    bool Fresh,
    bool Refreshing,
    bool Loaded,
    long BuiltAtUtcTicks,
    int EntryCount,
    int DirectoriesScanned,
    bool Truncated,
    bool Persisted,
    bool WatcherActive,
    int DirtyFolderCount,
    string? LastError,
    string EngineMode = "scan",
    bool UsnAvailable = false,
    string? UsnUnavailableReason = null,
    long LastUsn = 0,
    ulong JournalId = 0,
    long LastSyncUtcTicks = 0)
{
    public DateTime? BuiltAtUtc => BuiltAtUtcTicks <= 0 ? null : new DateTime(BuiltAtUtcTicks, DateTimeKind.Utc);
    public DateTime? LastSyncUtc => LastSyncUtcTicks <= 0 ? null : new DateTime(LastSyncUtcTicks, DateTimeKind.Utc);
}

public sealed record IndexWorkerStatus(
    int Pid,
    string IndexDirectory,
    double TtlSeconds,
    int MaxEntries,
    int MaxDirectories,
    int MaxDepth,
    int MaxCachedRoots,
    long MaxCachedBytes,
    int CachedRoots,
    long CachedBytes,
    long WorkingSetBytes,
    IReadOnlyList<IndexRootState> Roots,
    bool UsnEnabled = false,
    long LastUsnSyncUtcTicks = 0);

public sealed record IndexTrimResult(
    long BeforeWorkingSetBytes,
    long AfterWorkingSetBytes,
    long BeforeManagedBytes,
    long AfterManagedBytes,
    int ClearedRoots,
    int ClearedWatchers);

public sealed record IndexWorkerSearchResult(SearchOutcome Outcome, IndexRootState Index);

public sealed record IndexWorkerRefreshResult(IndexRootState Index, bool Cancelled);
