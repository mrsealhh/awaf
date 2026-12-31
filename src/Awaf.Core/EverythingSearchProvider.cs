using System.Runtime.InteropServices;
using System.Text;

namespace Awaf.Core;

/// <summary>
/// Optional host integration with Everything (voidtools) via its SDK DLL. When Everything + Everything64.dll is
/// installed, global filename queries are delegated to the Everything service (zero index memory in Awaf's own
/// process); when unavailable or the query uses Awaf-only filters, callers transparently fall back to the built-in
/// compact index.
/// </summary>
public static class EverythingSearchProvider
{
    const uint RequestFullPath = 0x00000004;
    const uint RequestSize = 0x00000010;
    const uint RequestDateModified = 0x00000020;
    const uint RequestDateCreated = 0x00000040;
    const uint RequestAttributes = 0x00000100;
    const uint ErrorIpc = 2;
    const uint ErrorMemory = 4;

    static readonly object s_gate = new();
    static EverythingApi? s_api;
    static string? s_apiPath;

    public sealed record SearchResult(bool Succeeded, SearchOutcome? Outcome, string? Error, bool UsedEverything);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void SetSearchWDelegate(IntPtr lpString);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void SetRequestFlagsDelegate(uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void SetMatchCaseDelegate(int matchCase);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void SetRegexDelegate(int regex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate void SetMaxDelegate(uint max);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int QueryWDelegate(int wait);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate uint GetNumResultsDelegate();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate uint GetResultFullPathNameWDelegate(uint index, IntPtr lpString, uint nMaxCount);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int IsFolderResultDelegate(uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetResultSizeDelegate(uint index, out long size);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetResultDateModifiedDelegate(uint index, out long fileTime);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetResultDateCreatedDelegate(uint index, out long fileTime);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate uint GetResultAttributesDelegate(uint index);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate uint GetLastErrorDelegate();

    sealed class EverythingApi : IDisposable
    {
        IntPtr _handle;
        public SetSearchWDelegate SetSearchW = null!;
        public SetRequestFlagsDelegate SetRequestFlags = null!;
        public SetMatchCaseDelegate SetMatchCase = null!;
        public SetRegexDelegate SetRegex = null!;
        public SetMaxDelegate SetMax = null!;
        public QueryWDelegate QueryW = null!;
        public GetNumResultsDelegate GetNumResults = null!;
        public GetResultFullPathNameWDelegate GetResultFullPathNameW = null!;
        public IsFolderResultDelegate IsFolderResult = null!;
        public GetResultSizeDelegate GetResultSize = null!;
        public GetResultDateModifiedDelegate GetResultDateModified = null!;
        public GetResultDateCreatedDelegate GetResultDateCreated = null!;
        public GetResultAttributesDelegate GetResultAttributes = null!;
        public GetLastErrorDelegate GetLastError = null!;

        public EverythingApi(string path)
        {
            _handle = NativeLibrary.Load(path);
            T Bind<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_handle, name));
            SetSearchW = Bind<SetSearchWDelegate>("Everything_SetSearchW");
            SetRequestFlags = Bind<SetRequestFlagsDelegate>("Everything_SetRequestFlags");
            SetMatchCase = Bind<SetMatchCaseDelegate>("Everything_SetMatchCase");
            SetRegex = Bind<SetRegexDelegate>("Everything_SetRegex");
            SetMax = Bind<SetMaxDelegate>("Everything_SetMax");
            QueryW = Bind<QueryWDelegate>("Everything_QueryW");
            GetNumResults = Bind<GetNumResultsDelegate>("Everything_GetNumResults");
            GetResultFullPathNameW = Bind<GetResultFullPathNameWDelegate>("Everything_GetResultFullPathNameW");
            IsFolderResult = Bind<IsFolderResultDelegate>("Everything_IsFolderResult");
            GetResultSize = Bind<GetResultSizeDelegate>("Everything_GetResultSize");
            GetResultDateModified = Bind<GetResultDateModifiedDelegate>("Everything_GetResultDateModified");
            GetResultDateCreated = Bind<GetResultDateCreatedDelegate>("Everything_GetResultDateCreated");
            GetResultAttributes = Bind<GetResultAttributesDelegate>("Everything_GetResultAttributes");
            GetLastError = Bind<GetLastErrorDelegate>("Everything_GetLastError");
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                try { NativeLibrary.Free(_handle); } catch { }
                _handle = IntPtr.Zero;
            }
        }
    }

    /// <summary>Resolves an explicit SDK DLL path, env override, app directory, then common Everything install dirs.</summary>
    public static bool TryResolveDll(string? explicitPath, out string path)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitPath)) candidates.Add(explicitPath.Trim().Trim('"'));
        string? env = Environment.GetEnvironmentVariable("AWAF_EVERYTHING_DLL");
        if (!string.IsNullOrWhiteSpace(env)) candidates.Add(env.Trim().Trim('"'));
        string? baseDir = AppContext.BaseDirectory;
        if (!string.IsNullOrEmpty(baseDir))
        {
            candidates.Add(Path.Combine(baseDir, "Everything64.dll"));
            candidates.Add(Path.Combine(baseDir, "Everything", "Everything64.dll"));
            candidates.Add(Path.Combine(baseDir, "tools", "Everything64.dll"));
        }
        string? programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programFiles))
            candidates.Add(Path.Combine(programFiles, "Everything", "Everything64.dll"));
        string? programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrEmpty(programFilesX86))
            candidates.Add(Path.Combine(programFilesX86, "Everything", "Everything64.dll"));
        foreach (string candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate))
                {
                    path = Path.GetFullPath(candidate);
                    return true;
                }
            }
            catch { }
        }
        path = "";
        return false;
    }

    public static bool IsAvailable(string? explicitPath) => TryResolveDll(explicitPath, out _);

    /// <summary>
    /// Runs a global filename query through Everything. Returns Succeeded=false when the SDK/running instance is
    /// unavailable or the query uses Awaf-only structured filters so the caller can fall back to the built-in index.
    /// </summary>
    public static SearchResult SearchGlobal(
        IReadOnlyList<string> roots,
        SearchQuery query,
        bool includeHidden,
        int maxResults,
        string? explicitDllPath,
        CancellationToken ct = default)
    {
        if (query.IsEmpty || query.HasFilters || query.Terms.Count == 0 || roots.Count == 0)
            return new SearchResult(false, null, null, false);
        if (!TryResolveDll(explicitDllPath, out string dllPath))
            return new SearchResult(false, null, Awaf.Core.Loc.T("未找到 Everything64.dll。"), false);
        ct.ThrowIfCancellationRequested();
        lock (s_gate)
        {
            try
            {
                if (s_api is null || !string.Equals(s_apiPath, dllPath, StringComparison.OrdinalIgnoreCase))
                {
                    s_api?.Dispose();
                    s_api = new EverythingApi(dllPath);
                    s_apiPath = dllPath;
                }
                EverythingApi api = s_api;
                string terms = string.Join(' ', query.Terms.Select(t => t.Contains(' ') ? "\"" + t.Replace("\"", "") + "\"" : t));
                IntPtr searchPtr = Marshal.StringToHGlobalUni(terms);
                try
                {
                    api.SetSearchW(searchPtr);
                }
                finally { Marshal.FreeHGlobal(searchPtr); }
                api.SetRequestFlags(RequestFullPath | RequestSize | RequestDateModified | RequestDateCreated | RequestAttributes);
                api.SetMatchCase(0);
                api.SetRegex(0);
                api.SetMax((uint)Math.Clamp(maxResults, 1, 100_000));
                if (api.QueryW(1) == 0)
                {
                    uint err = 0;
                    try { err = api.GetLastError(); } catch { }
                    return new SearchResult(false, null, err == ErrorIpc ? Awaf.Core.Loc.T("Everything 未运行或 IPC 不可用。") : Awaf.Core.Loc.T($"Everything 查询失败（{err}）。"), false);
                }
                uint count = api.GetNumResults();
                var hits = new List<SearchHit>((int)Math.Min(count, (uint)maxResults));
                int bufferChars = 32768;
                IntPtr buffer = Marshal.AllocHGlobal(bufferChars * sizeof(char));
                try
                {
                    for (uint i = 0; i < count; i++)
                    {
                        ct.ThrowIfCancellationRequested();
                        api.GetResultFullPathNameW(i, buffer, (uint)bufferChars);
                        string path = Marshal.PtrToStringUni(buffer) ?? "";
                        if (path.Length == 0) continue;
                        string? root = MatchRoot(path, roots);
                        if (root is null) continue;
                        bool isFolder = api.IsFolderResult(i) != 0;
                        uint attrs = api.GetResultAttributes(i);
                        bool isHidden = (attrs & 0x2) != 0;
                        bool isSystem = (attrs & 0x4) != 0;
                        if (!includeHidden && (isHidden || isSystem)) continue;
                        long size = 0;
                        if (!isFolder) api.GetResultSize(i, out size);
                        DateTime modified = ReadTime(api.GetResultDateModified, i);
                        DateTime created = ReadTime(api.GetResultDateCreated, i);
                        string relativeFull = path.Length > root.Length ? path[root.Length..] : "";
                        relativeFull = relativeFull.TrimStart('\\', '/');
                        int slash = relativeFull.LastIndexOfAny(['\\', '/']);
                        string relativeFolder = slash < 0 ? "" : relativeFull[..slash];
                        string name = slash < 0 ? relativeFull : relativeFull[(slash + 1)..];
                        if (name.Length == 0) continue;
                        string? ext = isFolder ? null : Path.GetExtension(name);
                        int score = query.ScoreName(name);
                        if (score < 0) continue;
                        FileEntry entry = new(
                            path, name, ext, isFolder, isHidden, isSystem, (attrs & 0x400) != 0,
                            isFolder ? 0 : Math.Max(0, size), modified, created,
                            FileClassifier.Classify(name, isFolder), null);
                        hits.Add(new SearchHit(entry, relativeFolder, score));
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
                FileSearchService.SortHits(hits);
                bool truncated = hits.Count > maxResults || count >= (uint)Math.Clamp(maxResults, 1, 100_000);
                if (hits.Count > maxResults) hits.RemoveRange(maxResults, hits.Count - maxResults);
                int dirs = 0;
                foreach (string r in roots)
                    if (r.Length > 0) dirs++;
                SearchOutcome outcome = new(
                    roots[0], query.Raw, hits, dirs, truncated, TimeSpan.Zero, null, FromIndex: true,
                    FilterSummary: null, FilterLabels: null, Warnings: query.Warnings.Count > 0 ? query.Warnings : null);
                return new SearchResult(true, outcome, null, true);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new SearchResult(false, null, Awaf.Core.Loc.T("Everything 查询不可用：") + ex.Message, false);
            }
        }
    }

    static DateTime ReadTime(GetResultDateModifiedDelegate fn, uint index)
    {
        if (fn(index, out long ft) == 0 || ft <= 0) return default;
        try { return DateTime.FromFileTimeUtc(ft).ToLocalTime(); } catch { return default; }
    }

    static DateTime ReadTime(GetResultDateCreatedDelegate fn, uint index)
    {
        if (fn(index, out long ft) == 0 || ft <= 0) return default;
        try { return DateTime.FromFileTimeUtc(ft).ToLocalTime(); } catch { return default; }
    }

    static string? MatchRoot(string path, IReadOnlyList<string> roots)
    {
        foreach (string root in roots)
        {
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return root;
            if (!root.EndsWith('\\') && path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)) return root + "\\";
        }
        return null;
    }
}
