using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

/// <summary>
/// State and actions for the "AI 活动" audit view. Headless/test stores (persist:false or a non-default
/// settings path) resolve no ledger at all, so they never read the real user's
/// <c>%LOCALAPPDATA%\Awaf\agent\ledger.jsonl</c>; tests inject a temporary file through
/// <see cref="AgentLedgerPathOverride"/>.
/// </summary>
public sealed partial class AwafStore
{
    CancellationTokenSource? _agentActivityCts;
    AgentActivitySnapshot? _agentActivitySnapshot;
    string? _agentLedgerPathOverride;

    /// <summary>Whether the full-window AI activity modal is open.</summary>
    public State<bool> AgentActivityOpen { get; } = new(false);

    /// <summary>Selected aggregation period: "24h", "7d" or "30d".</summary>
    public State<string> AgentActivityPeriod { get; } = new(AgentActivityPeriods.Last24Hours);

    /// <summary>Bumps whenever the AI activity snapshot, loading state or period changes.</summary>
    public State<int> AgentActivityVersion { get; } = new(0);

    /// <summary>True while the ledger is being parsed off the UI thread.</summary>
    public State<bool> AgentActivityLoading { get; } = new(false);

    /// <summary>Focus target for the AI activity panel (Esc handling and keyboard flow).</summary>
    public Ref<Element> AgentActivityPanelRef { get; } = new();

    /// <summary>
    /// Explicit ledger path for tests or specialized hosts. A null value restores automatic resolution
    /// (production persistent stores use <see cref="AppPaths.AgentLedgerFile"/>; headless/test stores use none).
    /// An empty value disables the ledger view.
    /// </summary>
    public string? AgentLedgerPathOverride
    {
        get => _agentLedgerPathOverride;
        set
        {
            _agentLedgerPathOverride = value;
            _agentActivitySnapshot = null;
            AgentActivityVersion.Value++;
        }
    }

    public AgentActivitySnapshot? AgentActivitySnapshot => _agentActivitySnapshot;

    /// <summary>Resolved ledger path, or an empty string when this store does not read a ledger.</summary>
    public string AgentActivityLedgerPath => ResolveAgentLedgerPath() ?? "";

    public string CurrentAgentActivityPeriod => AgentActivityPeriods.Normalize(AgentActivityPeriod.Peek());

    public string AgentActivityPeriodLabel => AgentActivityPeriods.Label(AgentActivityPeriod.Peek());

    /// <summary>
    /// Resolves the ledger path for this store. Only a persistent production store using the default settings
    /// location reads the real user ledger; headless/test stores resolve null unless explicitly overridden.
    /// </summary>
    string? ResolveAgentLedgerPath()
    {
        if (_agentLedgerPathOverride is not null)
        {
            string trimmed = _agentLedgerPathOverride.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
        if (!_persist || _disposed) return null;
        return string.Equals(_settingsPath, AppPaths.SettingsFile, StringComparison.OrdinalIgnoreCase)
            ? AppPaths.AgentLedgerFile
            : null;
    }

    // ---- Open / close / actions -----------------------------------------------------------------------

    public void OpenAgentActivity()
    {
        if (_disposed) return;
        if (!AgentActivityOpen.Peek())
        {
            AgentActivityOpen.Value = true;
            AgentActivityVersion.Value++;
        }
        CloseContextMenu();
        CloseTabMenu();
        if (CommandOpen.Peek()) CloseCommandPalette();
        if (QuickLookOpen.Peek()) CloseQuickLook();
        if (TaskCenterOpen.Peek()) CloseTaskCenter();
        if (HistoryOpen.Peek()) CloseHistory();
        if (QuickSearchOpen.Peek()) CloseQuickSearch();
        if (SettingsOpen.Peek()) CloseSettings();
        if (Dialog.Peek() is not null) CloseDialog();
        AgentActivityPeriod.Value = AgentActivityPeriods.Normalize(AgentActivityPeriod.Peek());
        RefreshAgentActivity();
        FocusLater(AgentActivityPanelRef);
    }

    public void CloseAgentActivity()
    {
        if (!AgentActivityOpen.Peek()) return;
        AgentActivityOpen.Value = false;
        CancelAgentActivityRefresh();
        AgentActivityLoading.Value = false;
        AgentActivityVersion.Value++;
        FocusListSoon();
        SchedulePostUseMemoryTrim();
    }

    public void ToggleAgentActivity()
    {
        if (AgentActivityOpen.Peek()) CloseAgentActivity();
        else OpenAgentActivity();
    }

    public void SetAgentActivityPeriod(string period)
    {
        if (_disposed) return;
        string normalized = AgentActivityPeriods.Normalize(period);
        if (!string.Equals(AgentActivityPeriod.Peek(), normalized, StringComparison.Ordinal))
            AgentActivityPeriod.Value = normalized;
        AgentActivityVersion.Value++;
        if (AgentActivityOpen.Peek()) RefreshAgentActivity();
    }

    /// <summary>Reloads the ledger asynchronously (parsing runs off the UI thread; stale loads are discarded).</summary>
    public void RefreshAgentActivity()
    {
        if (_disposed) return;
        CancelAgentActivityRefresh();
        string period = AgentActivityPeriods.Normalize(AgentActivityPeriod.Peek());
        if (!string.Equals(AgentActivityPeriod.Peek(), period, StringComparison.Ordinal))
            AgentActivityPeriod.Value = period;
        string? ledgerPath = ResolveAgentLedgerPath();
        DateTime nowUtc = DateTime.UtcNow;
        AgentActivityLoading.Value = true;
        AgentActivityVersion.Value++;

        bool exists = ledgerPath is not null && AgentActivityService.LedgerExists(ledgerPath);
        if (ledgerPath is null || !exists)
        {
            _agentActivitySnapshot = AgentActivityService.BuildEmpty(period, nowUtc, ledgerPath ?? "");
            AgentActivityLoading.Value = false;
            AgentActivityVersion.Value++;
            return;
        }

        // Without a mounted host/dispatcher (pure store tests) parse synchronously so state is immediately
        // observable; mounted apps parse on a worker thread and marshal the result back to the UI thread.
        if (_uiRoot?.Host?.Dispatcher is null)
        {
            try
            {
                _agentActivitySnapshot = AgentActivityService.BuildSnapshot(ledgerPath, period, nowUtc);
            }
            catch (Exception ex)
            {
                AppPaths.Log("agent-activity", ex);
                _agentActivitySnapshot = AgentActivityService.BuildEmpty(period, nowUtc, ledgerPath, Awaf.Core.Loc.T("读取 AI 活动记录失败：") + ex.Message);
            }
            AgentActivityLoading.Value = false;
            AgentActivityVersion.Value++;
            return;
        }

        var cts = new CancellationTokenSource();
        _agentActivityCts = cts;
        _ = LoadAgentActivityAsync(ledgerPath!, period, nowUtc, cts);
    }

    async Task LoadAgentActivityAsync(string ledgerPath, string period, DateTime nowUtc, CancellationTokenSource cts)
    {
        AgentActivitySnapshot? snapshot = null;
        bool cancelled = false;
        try
        {
            CancellationToken ct = cts.Token;
            snapshot = await Task.Run(() => AgentActivityService.BuildSnapshot(ledgerPath, period, nowUtc, cancellationToken: ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("agent-activity", ex);
            snapshot = AgentActivityService.BuildEmpty(period, nowUtc, ledgerPath, Awaf.Core.Loc.T("读取 AI 活动记录失败：") + ex.Message);
        }

        try { await SwitchToUiThread(); } catch { }
        bool current = ReferenceEquals(_agentActivityCts, cts);
        if (current) _agentActivityCts = null;
        cts.Dispose();
        if (_disposed || !current) return;
        if (!cancelled)
            _agentActivitySnapshot = snapshot ?? AgentActivityService.BuildEmpty(period, nowUtc, ledgerPath);
        AgentActivityLoading.Value = false;
        AgentActivityVersion.Value++;
    }

    void CancelAgentActivityRefresh()
    {
        var cts = _agentActivityCts;
        _agentActivityCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
    }

    /// <summary>Builds the JSON report for the current snapshot (empty string before the first load).</summary>
    public string BuildAgentActivityReportJson() =>
        _agentActivitySnapshot is null ? "" : AgentActivityService.BuildJsonReport(_agentActivitySnapshot);

    /// <summary>Builds the CSV summary for the current snapshot (empty string before the first load).</summary>
    public string BuildAgentActivityReportCsv() =>
        _agentActivitySnapshot is null ? "" : AgentActivityService.BuildCsv(_agentActivitySnapshot);

    public void CopyAgentActivityReport()
    {
        if (_disposed) return;
        var snapshot = _agentActivitySnapshot;
        if (snapshot is null)
        {
            Notify(Awaf.Core.Loc.T("AI 活动统计尚未加载完成。"), NoticeKind.Info);
            return;
        }
        string json = AgentActivityService.BuildJsonReport(snapshot);
        _ = CopyTextAsync(json, Awaf.Core.Loc.T("AI 活动报告（JSON）已复制到剪贴板"));
    }

    /// <summary>Asks for confirmation, then clears the metadata-only AI ledger file.</summary>
    public void RequestClearAgentActivity()
    {
        if (_disposed) return;
        string? path = ResolveAgentLedgerPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            Notify(Awaf.Core.Loc.T("当前环境未启用 AI 活动记录。"), NoticeKind.Info);
            return;
        }
        var snapshot = _agentActivitySnapshot;
        bool fileExists = AgentActivityService.LedgerExists(path);
        if ((snapshot?.TotalRecords ?? 0) == 0 && !fileExists)
        {
            Notify(Awaf.Core.Loc.T("AI 活动记录已经为空。"), NoticeKind.Info);
            return;
        }
        OpenConfirm(Awaf.Core.Loc.T("清空 AI 活动记录"), Awaf.Core.Loc.T("仅删除本机 AI 调用审计记录，不影响任何文件。"), Awaf.Core.Loc.T("清空"), true, () =>
        {
            CloseDialog();
            ClearAgentActivityLedger();
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Clears the ledger immediately. Only intended for explicit user confirmation or direct store tests.
    /// </summary>
    public bool ClearAgentActivityLedger()
    {
        if (_disposed) return false;
        string? path = ResolveAgentLedgerPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            Notify(Awaf.Core.Loc.T("当前环境未启用 AI 活动记录。"), NoticeKind.Info);
            return false;
        }
        if (!AgentActivityService.ClearLedger(path))
        {
            Notify(Awaf.Core.Loc.T("清空 AI 活动记录失败，请检查文件是否被占用或没有写入权限。"), NoticeKind.Error);
            return false;
        }
        _agentActivitySnapshot = AgentActivityService.BuildEmpty(AgentActivityPeriods.Normalize(AgentActivityPeriod.Peek()), DateTime.UtcNow, path);
        AgentActivityLoading.Value = false;
        AgentActivityVersion.Value++;
        Notify(Awaf.Core.Loc.T("已清空 AI 活动记录。"), NoticeKind.Success);
        if (AgentActivityOpen.Peek())
        {
            RefreshAgentActivity();
            FocusLater(AgentActivityPanelRef);
        }
        return true;
    }
}
