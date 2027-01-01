using System.Diagnostics;
using System.Net.Http;
using Awaf.Core;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    int _updateGeneration;
    CancellationTokenSource? _updateCts;
    bool _ownsUpdateHttp;
    bool _ownsDirectUpdateHttp;
    bool _updatesDisposed;
    HttpClient? _directUpdateHttp;
    CancellationTokenSource? _periodicUpdateCts;
    int _periodicUpdateStarted;

    public State<bool> AutoCheckUpdates { get; } = new(true);
    public State<UpdateSnapshot> Update { get; } = new(new UpdateSnapshot(
        UpdatePhase.Idle, null, 0, 0, 0, Awaf.Core.Loc.T("尚未检查更新")));

    public static Version CurrentAppVersion =>
        UpdateService.Normalize(typeof(AwafStore).Assembly.GetName().Version ?? new Version(0, 9, 0));

    public static string CurrentVersionText => CurrentAppVersion.ToString(3);

    public static Version CurrentAwAuiVersion =>
        UpdateService.Normalize(typeof(AwAUI.Platform.WindowDecorations).Assembly.GetName().Version ?? new Version(0, 3, 0));

    public static string CurrentAwAuiVersionText => CurrentAwAuiVersion.ToString(3);

    bool? _selfUpdateOverride;

    public bool CanSelfUpdate => _selfUpdateOverride ?? UpdateInstaller.ResolveSelfUpdateTarget() is not null;

    HttpClient GetUpdateHttp()
    {
        if (_updateHttp is not null) return _updateHttp;
        if (_injectedUpdateHttp is not null) return _updateHttp = _injectedUpdateHttp;
        _ownsUpdateHttp = true;
        return _updateHttp = UpdateService.CreateHttpClient();
    }

    HttpClient? GetDirectUpdateHttp()
    {
        // In production this is a no-proxy fallback client; tests may inject a deterministic replacement.
        if (_injectedUpdateHttp is not null) return _injectedDirectUpdateHttp;
        if (_directUpdateHttp is not null) return _directUpdateHttp;
        _ownsDirectUpdateHttp = true;
        return _directUpdateHttp = UpdateService.CreateDirectHttpClient();
    }

    void DisposeUpdates()
    {
        if (_updatesDisposed) return;
        _updatesDisposed = true;
        _updateGeneration++;
        var periodic = _periodicUpdateCts;
        _periodicUpdateCts = null;
        if (periodic is not null)
        {
            try { periodic.Cancel(); } catch { }
            periodic.Dispose();
        }
        CancelUpdateOperation();
        if (_ownsUpdateHttp) { try { _updateHttp?.Dispose(); } catch { } }
        if (_ownsDirectUpdateHttp) { try { _directUpdateHttp?.Dispose(); } catch { } }
        _updateHttp = null;
        _directUpdateHttp = null;
    }

    static bool IsUpdateTransportFailure(string? message)
    {
        string text = message ?? "";
        return text.Contains("SSL", StringComparison.OrdinalIgnoreCase) ||
               text.Contains(Awaf.Core.Loc.T("连接"), StringComparison.Ordinal) ||
               text.Contains(Awaf.Core.Loc.T("超时"), StringComparison.Ordinal) ||
               text.Contains(Awaf.Core.Loc.T("下载更新包失败"), StringComparison.Ordinal) ||
               text.Contains(Awaf.Core.Loc.T("准备更新失败"), StringComparison.Ordinal);
    }

    void CancelUpdateOperation()
    {
        var cts = _updateCts;
        _updateCts = null;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        cts.Dispose();
    }

    public void ScheduleStartupUpdateCheck()
    {
        _ = DelayedStartupCheckAsync();
        StartPeriodicUpdateCheck();
    }

    void StartPeriodicUpdateCheck()
    {
        if (_updatesDisposed || Interlocked.Exchange(ref _periodicUpdateStarted, 1) != 0) return;
        var cts = new CancellationTokenSource();
        _periodicUpdateCts = cts;
        _ = PeriodicUpdateCheckLoopAsync(cts.Token);
    }

    async Task PeriodicUpdateCheckLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Long-lived background checks keep the title-bar update badge fresh without requiring a restart.
                await Task.Delay(TimeSpan.FromHours(4), token).ConfigureAwait(false);
                await SwitchToUiThread();
                if (_disposed || _updatesDisposed || token.IsCancellationRequested) return;
                if (!AutoCheckUpdates.Peek()) continue;
                await CheckAndNotifyAsync();
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    async Task DelayedStartupCheckAsync()
    {
        try
        {
            await Task.Delay(3200).ConfigureAwait(false);
            await SwitchToUiThread();
        }
        catch { return; }
        if (_disposed || !AutoCheckUpdates.Peek()) return;
        await CheckAndNotifyAsync();
    }

    internal async Task CheckAndNotifyAsync()
    {
        await CheckForUpdatesAsync(userInitiated: false);
        if (_disposed) return;
        var snap = Update.Peek();
        if (snap.Phase != UpdatePhase.Available || snap.Latest is not { } release ||
            string.Equals(SkippedUpdateVersion.Peek(), release.VersionText, StringComparison.OrdinalIgnoreCase) ||
            _updateInstallLaunched)
            return;

        var dialog = Dialog.Peek();
        if (dialog?.Kind == DialogKind.Update) return;
        // Automatic checks surface the result directly: when the app is idle, open the update dialog so
        // the user can choose "download and install", "skip this version" or "later" without hunting for
        // an update entry. Never interrupt another dialog or an open overlay; fall back to a toast then.
        if (dialog is null && !SettingsOpen.Peek() && !CommandOpen.Peek() && !QuickLookOpen.Peek() &&
            !TaskCenterOpen.Peek() && !HistoryOpen.Peek() && !AgentActivityOpen.Peek() &&
            !QuickSearchOpen.Peek() && ContextMenu.Peek() is null && TabMenu.Peek() is null)
        {
            OpenUpdateDialog();
            return;
        }
        Notify(Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}"), NoticeKind.Info, Awaf.Core.Loc.T("查看更新"), OpenUpdateDialog);
    }

    public void ToggleSkipUpdateVersion(ReleaseInfo release)
    {
        bool skipping = !string.Equals(SkippedUpdateVersion.Peek(), release.VersionText, StringComparison.OrdinalIgnoreCase);
        SkippedUpdateVersion.Value = skipping ? release.VersionText : null;
        Persist();
        if (skipping)
        {
            CloseDialog();
            Notify(Awaf.Core.Loc.T($"已跳过 v{release.VersionText} 的启动提示；仍可随时手动检查更新。"), NoticeKind.Info, Awaf.Core.Loc.T("取消跳过"), () =>
            {
                SkippedUpdateVersion.Value = null;
                Persist();
                OpenUpdateDialog();
            });
        }
        else
        {
            Notify(Awaf.Core.Loc.T($"已恢复 v{release.VersionText} 的更新提示。"), NoticeKind.Info);
        }
    }

    public void ToggleAutoCheckUpdates()
    {
        AutoCheckUpdates.Value = !AutoCheckUpdates.Peek();
        Persist();
        if (AutoCheckUpdates.Peek() && Dialog.Peek()?.Kind != DialogKind.Update)
        {
            StartPeriodicUpdateCheck();
            _ = CheckAndNotifyAsync();
        }
    }

    public void OpenUpdateDialog()
    {
        if (_disposed) return;
        CloseQuickLook();
        CloseContextMenu();
        CommandOpen.Value = false;
        SettingsOpen.Value = false;
        Dialog.Value = new DialogState(DialogKind.Update, Awaf.Core.Loc.T("软件更新"), Update.Peek().Message);
        var phase = Update.Peek().Phase;
        if (phase is UpdatePhase.Idle or UpdatePhase.UpToDate or UpdatePhase.Failed)
            _ = CheckForUpdatesAsync(userInitiated: true);
    }

    public void OpenExternalUrl(string? url)
    {
        if (!UpdateService.IsAllowedExternalUrl(url, out var uri))
        {
            Notify(Awaf.Core.Loc.T("已阻止打开非 GitHub 链接。"), NoticeKind.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Notify(Awaf.Core.Loc.T("无法打开浏览器：") + ex.Message, NoticeKind.Error);
        }
    }

    public void OpenGitHubReleases() => OpenExternalUrl(UpdateService.ReleasesPageUrl);
    public void OpenGitHubRepository() => OpenExternalUrl(UpdateService.RepositoryUrl);
    public void OpenGitHubPage() => OpenExternalUrl(UpdateService.PagesUrl);
    public void OpenUpdateReleasePage(ReleaseInfo? release = null)
    {
        string url = release?.HtmlUrl is { Length: > 0 } html && UpdateService.IsAllowedExternalUrl(html, out _)
            ? html
            : UpdateService.ReleasesPageUrl;
        OpenExternalUrl(url);
    }

    public async Task<UpdateSnapshot> CheckForUpdatesAsync(bool userInitiated)
    {
        if (_disposed || _updatesDisposed) return Update.Peek();
        var phase = Update.Peek().Phase;
        if (phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Ready) return Update.Peek();

        int generation = ++_updateGeneration;
        CancelUpdateOperation();
        var cts = new CancellationTokenSource();
        _updateCts = cts;
        var previous = Update.Peek();
        Update.Value = previous with
        {
            Phase = UpdatePhase.Checking,
            Progress = 0,
            Error = null,
            Message = Awaf.Core.Loc.T("正在连接 GitHub Releases 检查最新版本…"),
        };

        UpdateCheckOutcome outcome;
        try
        {
            outcome = await UpdateService.FetchLatestAsync(GetUpdateHttp(), CurrentAppVersion, cts.Token).ConfigureAwait(false);
            if (!outcome.Succeeded && GetDirectUpdateHttp() is { } directCheck)
            {
                try
                {
                    var directOutcome = await UpdateService.FetchLatestAsync(directCheck, CurrentAppVersion, cts.Token).ConfigureAwait(false);
                    if (directOutcome.Succeeded) outcome = directOutcome;
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) { throw; }
                catch { }
            }
        }
        catch (OperationCanceledException)
        {
            return Update.Peek();
        }
        catch (Exception ex)
        {
            outcome = new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("检查更新失败：") + ex.Message);
        }
        await SwitchToUiThread();
        if (_disposed || generation != _updateGeneration) return Update.Peek();
        if (_updateCts == cts) { _updateCts = null; cts.Dispose(); }

        if (!outcome.Succeeded || outcome.Release is not { } release)
        {
            string error = string.IsNullOrWhiteSpace(outcome.Message) ? Awaf.Core.Loc.T("检查更新失败。") : outcome.Message;
            Update.Value = previous with
            {
                Phase = UpdatePhase.Failed,
                CheckedAt = DateTime.Now,
                Error = error,
                Message = error,
                Progress = 0,
            };
            if (userInitiated) Notify(error, NoticeKind.Warning, Awaf.Core.Loc.T("打开发布页"), OpenGitHubReleases);
            return Update.Peek();
        }

        long assetSize = release.PortableAsset?.Size ?? 0;
        if (UpdateService.IsNewer(release, CurrentAppVersion))
        {
            Update.Value = new UpdateSnapshot(
                UpdatePhase.Available, release, 0, 0, assetSize,
                Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}"), DateTime.Now);
        }
        else
        {
            Update.Value = new UpdateSnapshot(
                UpdatePhase.UpToDate, release, 0, 0, assetSize,
                Awaf.Core.Loc.T($"已是最新版本 v{CurrentVersionText}"), DateTime.Now);
        }
        return Update.Peek();
    }

    public async Task<UpdateSnapshot> StartUpdateDownloadAsync()
    {
        if (_disposed || _updatesDisposed) return Update.Peek();
        var snap = Update.Peek();
        if (snap.Latest is not { } release) return snap;
        if (snap.Phase is UpdatePhase.Checking or UpdatePhase.Downloading) return snap;

        int generation = ++_updateGeneration;
        CancelUpdateOperation();
        var cts = new CancellationTokenSource();
        _updateCts = cts;
        Update.Value = snap with
        {
            Phase = UpdatePhase.Downloading,
            Progress = 0,
            BytesReceived = 0,
            BytesTotal = release.PortableAsset?.Size ?? 0,
            Error = null,
            DownloadPath = null,
            ExpectedSha256 = null,
            Message = Awaf.Core.Loc.T($"正在下载 v{release.VersionText} 的 Awaf.exe…"),
        };

        UpdateDownloadResult result;
        try
        {
            var progress = new UpdateProgressBridge(Update);
            result = await UpdateService.DownloadPortableAssetAsync(
                GetUpdateHttp(), release, _updateDirectory, progress, cts.Token).ConfigureAwait(false);
            if (result.Status == UpdateDownloadStatus.Failed && IsUpdateTransportFailure(result.Message) &&
                GetDirectUpdateHttp() is { } directDownload)
            {
                try
                {
                    var retried = await UpdateService.DownloadPortableAssetAsync(
                        directDownload, release, _updateDirectory, progress, cts.Token).ConfigureAwait(false);
                    if (retried.Status == UpdateDownloadStatus.Succeeded || result.Bytes == 0) result = retried;
                }
                catch (OperationCanceledException) when (cts.IsCancellationRequested) { throw; }
                catch { }
            }
        }
        catch (OperationCanceledException)
        {
            result = new UpdateDownloadResult(UpdateDownloadStatus.Canceled, null, null, 0, Awaf.Core.Loc.T("已取消下载。"));
        }
        await SwitchToUiThread();
        if (_disposed || generation != _updateGeneration) return Update.Peek();
        if (_updateCts == cts) { _updateCts = null; cts.Dispose(); }

        if (result.Status == UpdateDownloadStatus.Succeeded && result.FilePath is not null)
        {
            Update.Value = new UpdateSnapshot(
                UpdatePhase.Ready, release, 1, result.Bytes, Math.Max(result.Bytes, snap.BytesTotal),
                Awaf.Core.Loc.T($"更新 v{release.VersionText} 已下载并通过 SHA-256 校验"), DateTime.Now,
                result.FilePath, result.Sha256);
            if (CanSelfUpdate)
                Notify(Awaf.Core.Loc.T($"更新 v{release.VersionText} 已准备好，重启 Awaf 即可应用。"), NoticeKind.Success, Awaf.Core.Loc.T("立即安装"), InstallUpdateAndRestart);
            else
                Notify(Awaf.Core.Loc.T("更新已下载并校验；开发/非便携运行方式不会替换当前进程，请手动运行下载的文件。"), NoticeKind.Info);
        }
        else if (result.Status == UpdateDownloadStatus.Canceled)
        {
            Update.Value = snap with
            {
                Phase = UpdatePhase.Available,
                Progress = 0,
                BytesReceived = 0,
                BytesTotal = snap.Latest?.PortableAsset?.Size ?? 0,
                Error = null,
                Message = Awaf.Core.Loc.T($"已取消下载 v{release.VersionText}"),
            };
        }
        else
        {
            Update.Value = snap with
            {
                Phase = UpdatePhase.Failed,
                Progress = 0,
                BytesReceived = 0,
                Error = result.Message,
                Message = result.Message,
            };
            Notify(result.Message, NoticeKind.Error, Awaf.Core.Loc.T("重试"), () => _ = StartUpdateDownloadAsync());
        }
        return Update.Peek();
    }

    public void CancelUpdateDownload()
    {
        if (Update.Peek().Phase != UpdatePhase.Downloading) return;
        var cts = _updateCts;
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
    }

    bool _updateInstallLaunched;

    public void InstallUpdateAndRestart()
    {
        if (_updateInstallLaunched) return;
        var snap = Update.Peek();
        if (snap.Phase != UpdatePhase.Ready || snap.Latest is not { } release || string.IsNullOrEmpty(snap.DownloadPath))
            return;
        string file = snap.DownloadPath;
        if (!File.Exists(file))
        {
            Update.Value = snap with { Phase = UpdatePhase.Failed, Error = Awaf.Core.Loc.T("下载的更新包已不存在，请重新下载。"), Message = Awaf.Core.Loc.T("更新包已不存在，请重新下载。"), DownloadPath = null };
            return;
        }
        string? target = UpdateInstaller.ResolveSelfUpdateTarget();
        if (target is null)
        {
            Notify(Awaf.Core.Loc.T("当前为开发/非便携运行方式，无法应用内替换。请从下载位置运行新版本，或前往 GitHub Releases 下载安装版。"),
                NoticeKind.Info, Awaf.Core.Loc.T("打开发布页"), () => OpenUpdateReleasePage(release));
            return;
        }
        try
        {
            string actual = UpdateService.ComputeFileSha256(file);
            if (!string.Equals(actual, snap.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Update.Value = snap with { Phase = UpdatePhase.Failed, Error = Awaf.Core.Loc.T("更新包校验失败，请重新下载。"), Message = Awaf.Core.Loc.T("更新包 SHA-256 已变化，请重新下载。"), DownloadPath = null };
                return;
            }
            var psi = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file) ?? "" };
            psi.ArgumentList.Add(UpdateInstaller.ApplyArgument);
            psi.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(target);
            var helper = Process.Start(psi);
            if (helper is null)
            {
                Notify(Awaf.Core.Loc.T("无法启动更新助手，请前往 GitHub Releases 手动下载。"), NoticeKind.Error, Awaf.Core.Loc.T("打开发布页"), () => OpenUpdateReleasePage(release));
                return;
            }
            _updateInstallLaunched = true;
            Update.Value = snap with { Message = Awaf.Core.Loc.T($"即将重启并应用 v{release.VersionText}…") };
            Persist();
            CloseWindow();
        }
        catch (Exception ex)
        {
            Update.Value = snap with { Phase = UpdatePhase.Failed, Error = Awaf.Core.Loc.T("无法启动更新：") + ex.Message, Message = Awaf.Core.Loc.T("无法启动更新：") + ex.Message };
            Notify(Awaf.Core.Loc.T("无法启动更新：") + ex.Message, NoticeKind.Error);
        }
    }

    /// <summary>Preview/test hook: show the update dialog for a synthetic release without network access.</summary>
    internal void PreviewUpdateDialog(ReleaseInfo release, UpdatePhase phase = UpdatePhase.Available, string? message = null, bool canSelfInstall = true)
    {
        _selfUpdateOverride = canSelfInstall;
        Update.Value = new UpdateSnapshot(
            phase, release, 0, 0, release.PortableAsset?.Size ?? 0,
            message ?? (phase == UpdatePhase.UpToDate ? Awaf.Core.Loc.T($"已是最新版本 v{CurrentVersionText}") : Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}")),
            DateTime.Now);
        Dialog.Value = new DialogState(DialogKind.Update, Awaf.Core.Loc.T("软件更新"), Update.Peek().Message);
    }

    sealed class UpdateProgressBridge(State<UpdateSnapshot> state) : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value) =>
            state.Update(s => s.Phase == UpdatePhase.Downloading
                ? s with { Progress = value.Fraction, BytesReceived = value.BytesReceived, BytesTotal = value.TotalBytes }
                : s);
    }
}
