using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Awaf.App;
using Awaf.Core;

namespace Awaf.Tests;

public sealed class UpdateServiceTests
{
    [Fact]
    public void VersionParsing_AndComparison_AreNumeric()
    {
        Assert.True(UpdateService.TryParseVersion("v0.3.0", out var v));
        Assert.Equal(new Version(0, 3, 0), v);
        Assert.True(UpdateService.TryParseVersion("0.2.10", out var newer));
        Assert.True(UpdateService.TryParseVersion("0.2.9", out var older));
        Assert.True(UpdateService.CompareVersions(newer, older) > 0);
        Assert.Equal(0, UpdateService.CompareVersions(new Version(0, 2, 2), new Version(0, 2, 2)));
        Assert.True(UpdateService.TryParseVersion("v1.2.3-beta.1", out var pre) && pre == new Version(1, 2, 3));
        Assert.False(UpdateService.TryParseVersion("release-latest", out _));
        Assert.False(UpdateService.TryParseVersion("", out _));
    }

    [Fact]
    public void ParseLatestRelease_ExtractsVersionNotesAssetsAndDigest()
    {
        string hash = new('A', 64);
        string json = ReleaseJson("v0.3.0", "Awaf v0.3.0 · Lens", "Adds things", "https://github.com/mrsealhh/awaf/releases/tag/v0.3.0",
            [("Awaf.exe", 13000000L, "https://github.com/mrsealhh/awaf/releases/download/v0.3.0/Awaf.exe", "sha256:" + hash),
             ("SHA256SUMS.txt", 120L, "https://github.com/mrsealhh/awaf/releases/download/v0.3.0/SHA256SUMS.txt", null)]);
        var outcome = UpdateService.ParseLatestRelease(json, new Version(0, 2, 2));
        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.NotNull(outcome.Release);
        Assert.Equal("v0.3.0", outcome.Release!.TagName);
        Assert.Equal("0.3.0", outcome.Release.VersionText);
        Assert.Equal("Adds things", outcome.Release.Body);
        Assert.Equal("https://github.com/mrsealhh/awaf/releases/tag/v0.3.0", outcome.Release.HtmlUrl);
        Assert.Equal(hash, outcome.Release.PortableAsset!.Sha256);
        Assert.Equal(13000000, outcome.Release.PortableAsset.Size);
        Assert.NotNull(outcome.Release.ChecksumsAsset);
        Assert.True(UpdateService.IsNewer(outcome.Release, new Version(0, 2, 2)));
        Assert.False(UpdateService.IsNewer(outcome.Release, new Version(0, 3, 0)));
        Assert.Contains("发现新版本", outcome.Message);

        var same = UpdateService.ParseLatestRelease(json, new Version(0, 3, 0));
        Assert.True(same.Succeeded);
        Assert.Contains("已是最新版本", same.Message);
    }

    [Fact]
    public void ParseLatestRelease_RejectsDraftPrereleaseAndMalformedPayloads()
    {
        string draft = ReleaseJson("v0.3.0", "draft", "notes", "https://github.com/mrsealhh/awaf/releases/tag/v0.3.0", [], draft: true);
        var draftOutcome = UpdateService.ParseLatestRelease(draft, new Version(0, 2, 2));
        Assert.False(draftOutcome.Succeeded);
        Assert.Contains("草稿", draftOutcome.Message);

        string pre = ReleaseJson("v0.3.0", "pre", "notes", "https://github.com/mrsealhh/awaf/releases/tag/v0.3.0", [], prerelease: true);
        var preOutcome = UpdateService.ParseLatestRelease(pre, new Version(0, 2, 2));
        Assert.False(preOutcome.Succeeded);
        Assert.Contains("预发布", preOutcome.Message);

        var invalid = UpdateService.ParseLatestRelease("{broken", new Version(0, 2, 2));
        Assert.False(invalid.Succeeded);

        string badTag = ReleaseJson("not-a-version", "x", "", "https://github.com/x", []);
        var badTagOutcome = UpdateService.ParseLatestRelease(badTag, new Version(0, 2, 2));
        Assert.False(badTagOutcome.Succeeded);
        Assert.Contains("版本标签", badTagOutcome.Message);
    }

    [Fact]
    public void Sha256SumsParser_FindsTheRequestedAsset()
    {
        string hash = new('B', 64);
        string other = new('C', 64);
        string sums = $"{other}  Awaf-Setup.exe\n{hash} *Awaf.exe\n{new string('D', 64)}  home-dark.png\n";
        Assert.True(UpdateService.TryExtractSha256FromSums(sums, "Awaf.exe", out string parsed));
        Assert.Equal(hash, parsed);
        Assert.False(UpdateService.TryExtractSha256FromSums(sums, "missing.exe", out _));
        Assert.False(UpdateService.TryExtractSha256FromSums("", "Awaf.exe", out _));
    }

    [Fact]
    public void AllowedExternalUrls_OnlyAllowHttpsGitHubHosts()
    {
        Assert.True(UpdateService.IsAllowedExternalUrl("https://github.com/mrsealhh/awaf/releases", out _));
        Assert.True(UpdateService.IsAllowedExternalUrl("https://mrsealhh.github.io/awaf/", out _));
        Assert.False(UpdateService.IsAllowedExternalUrl("http://github.com/mrsealhh/awaf", out _));
        Assert.False(UpdateService.IsAllowedExternalUrl("https://github.com.evil.example/awaf", out _));
        Assert.False(UpdateService.IsAllowedExternalUrl("https://evil.example/awaf.exe", out _));
        Assert.False(UpdateService.IsAllowedExternalUrl("file:///C:/Windows/System32/calc.exe", out _));
        Assert.False(UpdateService.IsAllowedExternalUrl(null, out _));
    }

    [Fact]
    public async Task Download_VerifiesSha256_ReportsProgress_AndWritesFinalFile()
    {
        using var ws = new TempWorkspace("update-download");
        byte[] payload = new byte[200_000];
        new Random(42).NextBytes(payload);
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string url = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        using var http = new HttpClient(new FakeHttpHandler(new() { [url] = () => FakeHttpHandler.Bytes(payload) }));
        var release = MakeRelease("v9.9.9", url, sha, payload.Length);
        var reports = new List<UpdateDownloadProgress>();
        string dir = ws.PathOf("updates");

        var result = await UpdateService.DownloadPortableAssetAsync(http, release, dir, new InlineProgress(reports.Add));
        Assert.Equal(UpdateDownloadStatus.Succeeded, result.Status);
        Assert.NotNull(result.FilePath);
        Assert.True(File.Exists(result.FilePath));
        Assert.Equal(payload.Length, result.Bytes);
        Assert.Equal(payload.Length, new FileInfo(result.FilePath!).Length);
        Assert.Equal(sha, result.Sha256);
        Assert.NotEmpty(reports);
        Assert.Equal(payload.Length, reports[^1].BytesReceived);
        Assert.Equal(payload.Length, reports[^1].TotalBytes);
        Assert.False(File.Exists(result.FilePath + ".part"));
    }

    [Fact]
    public async Task Download_MismatchedSha_DeletesOutputAndFails()
    {
        using var ws = new TempWorkspace("update-badhash");
        byte[] payload = Encoding.UTF8.GetBytes("malicious or truncated payload");
        string url = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        using var http = new HttpClient(new FakeHttpHandler(new() { [url] = () => FakeHttpHandler.Bytes(payload) }));
        var release = MakeRelease("v9.9.9", url, new string('0', 64), payload.Length);
        string dir = ws.PathOf("updates");

        var result = await UpdateService.DownloadPortableAssetAsync(http, release, dir);
        Assert.Equal(UpdateDownloadStatus.Failed, result.Status);
        Assert.Contains("SHA-256", result.Message);
        Assert.False(Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any());
    }

    [Fact]
    public async Task Download_FallsBackToChecksumsAsset_WhenDigestMissing_AndFailsWithoutAnyHash()
    {
        using var ws = new TempWorkspace("update-sums");
        byte[] payload = Encoding.UTF8.GetBytes("portable exe bytes");
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string sumsUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/SHA256SUMS.txt";
        string sums = $"{sha}  Awaf.exe\n";
        var handler = new FakeHttpHandler(new()
        {
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
            [sumsUrl] = () => FakeHttpHandler.Bytes(Encoding.UTF8.GetBytes(sums)),
        });
        using var http = new HttpClient(handler);
        var release = MakeRelease("v9.9.9", assetUrl, null, payload.Length, sumsUrl);
        var result = await UpdateService.DownloadPortableAssetAsync(http, release, ws.PathOf("updates"));
        Assert.Equal(UpdateDownloadStatus.Succeeded, result.Status);
        Assert.True(File.Exists(result.FilePath));

        var noHash = MakeRelease("v9.9.9", assetUrl, null, payload.Length, null);
        var failed = await UpdateService.DownloadPortableAssetAsync(http, noHash, ws.PathOf("updates2"));
        Assert.Equal(UpdateDownloadStatus.Failed, failed.Status);
        Assert.Contains("校验信息", failed.Message);
    }

    [Fact]
    public async Task Store_SkipVersion_PersistsAndCanBeCleared()
    {
        using var ws = new TempWorkspace("update-skip");
        byte[] payload = Encoding.UTF8.GetBytes("new build");
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string json = ReleaseJson("v9.9.9", "Awaf v9.9.9", "notes", "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9",
            [("Awaf.exe", payload.Length, assetUrl, "sha256:" + sha)]);
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(json),
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
        });
        using var http = new HttpClient(handler);
        string settingsPath = ws.PathOf("settings.json");
        using (var store = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("u")))
        {
            Assert.True(store.AutoCheckUpdates.Peek());
            var snap = await store.CheckForUpdatesAsync(userInitiated: true);
            Assert.Equal(UpdatePhase.Available, snap.Phase);
            store.ToggleSkipUpdateVersion(snap.Latest!);
            Assert.Equal("9.9.9", store.SkippedUpdateVersion.Peek());
            store.ToggleAutoCheckUpdates();
            Assert.False(store.AutoCheckUpdates.Peek());
        }
        using (var reloaded = new AwafStore(persist: true, settingsPath: settingsPath, restoreSession: false, autoLoad: false))
        {
            Assert.Equal("9.9.9", reloaded.SkippedUpdateVersion.Peek());
            Assert.False(reloaded.AutoCheckUpdates.Peek());
            reloaded.ToggleSkipUpdateVersion(MakeRelease("v9.9.9", assetUrl, sha, payload.Length));
            Assert.Null(reloaded.SkippedUpdateVersion.Peek());
        }
    }

    [Fact]
    public async Task Store_AutomaticUpdatePrompt_OpensDialog_AndRespectsSkipOrOpenOverlay()
    {
        using var ws = new TempWorkspace("update-auto-prompt");
        byte[] payload = Encoding.UTF8.GetBytes("new build");
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string json = ReleaseJson("v9.9.9", "Awaf v9.9.9", "notes", "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9",
            [("Awaf.exe", payload.Length, assetUrl, "sha256:" + sha)]);
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(json),
        });
        using var http = new HttpClient(handler);

        using (var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("u1")))
        {
            await store.CheckAndNotifyAsync();
            Assert.Equal(UpdatePhase.Available, store.Update.Peek().Phase);
            Assert.Equal(DialogKind.Update, store.Dialog.Peek()?.Kind);

            // "稍后" only closes the dialog; the available update still stays reachable from the title bar.
            store.CloseDialog();
            Assert.Null(store.Dialog.Peek());
            Assert.Equal(UpdatePhase.Available, store.Update.Peek().Phase);

            // "跳过此版本" persists the skip and suppresses later automatic prompts for that version.
            store.ToggleSkipUpdateVersion(store.Update.Peek().Latest!);
            Assert.Equal("9.9.9", store.SkippedUpdateVersion.Peek());
            Assert.Null(store.Dialog.Peek());
            await store.CheckAndNotifyAsync();
            Assert.Null(store.Dialog.Peek());
        }

        using (var busy = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("u2")))
        {
            busy.Dialog.Value = new DialogState(DialogKind.Prompt, "新建文件夹", "名称");
            await busy.CheckAndNotifyAsync();
            Assert.Equal(DialogKind.Prompt, busy.Dialog.Peek()?.Kind);
            Assert.Contains("发现新版本", busy.Notice.Peek()?.Text ?? "");
        }

        using (var overlay = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("u3")))
        {
            overlay.OpenSettings();
            await overlay.CheckAndNotifyAsync();
            Assert.True(overlay.SettingsOpen.Peek());
            Assert.Null(overlay.Dialog.Peek());
            Assert.Contains("发现新版本", overlay.Notice.Peek()?.Text ?? "");
        }
    }

    [Fact]
    public void TryRestoreBackup_RestoresThePreviousExecutable_AndMissingHelperLeavesTargetUntouched()
    {
        using var ws = new TempWorkspace("update-rollback");
        string target = ws.Write("Awaf.exe", "old-good");
        string backup = ws.Write("Awaf.exe.awaf-backup", "old-good");
        File.WriteAllText(target, "broken-new");
        UpdateInstaller.TryRestoreBackup(backup, target);
        Assert.Equal("old-good", File.ReadAllText(target));

        string missing = ws.PathOf("updates/missing.exe");
        Assert.Throws<FileNotFoundException>(() => UpdateInstaller.ReplaceExecutable(missing, target, target + ".backup2"));
        Assert.Equal("old-good", File.ReadAllText(target));
    }

    [Fact]
    public void ReplaceExecutable_SwapsTarget_KeepsBackup_AndCleansStage()
    {
        using var ws = new TempWorkspace("update-replace");
        string target = ws.Write("Awaf.exe", "old-version");
        string helper = ws.Write("updates/Awaf-9.9.9.exe", "new-version");
        string backup = target + ".awaf-backup";

        Assert.True(UpdateInstaller.ReplaceExecutable(helper, target, backup));
        Assert.Equal("new-version", File.ReadAllText(target));
        Assert.Equal("old-version", File.ReadAllText(backup));
        Assert.False(File.Exists(target + ".awaf-new"));
        Assert.Equal(UpdateService.ComputeFileSha256(helper), UpdateService.ComputeFileSha256(target));
    }

    [Fact]
    public async Task Store_ChecksUpdates_DownloadsAndReachesReady_WithInjectedHttp()
    {
        using var ws = new TempWorkspace("update-store");
        byte[] payload = new byte[128_000];
        new Random(7).NextBytes(payload);
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string json = ReleaseJson("v9.9.9", "v9.9.9 · Test Update", "- Fake release notes", "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9",
            [("Awaf.exe", payload.Length, assetUrl, "sha256:" + sha)]);
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(json),
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
        });
        using var http = new HttpClient(handler);
        string updateDir = ws.PathOf("updates");
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: updateDir);

        var checkedSnap = await store.CheckForUpdatesAsync(userInitiated: true);
        Assert.Equal(UpdatePhase.Available, checkedSnap.Phase);
        Assert.Equal("9.9.9", checkedSnap.Latest!.VersionText);
        Assert.Contains("发现新版本", checkedSnap.Message);

        var ready = await store.StartUpdateDownloadAsync();
        Assert.Equal(UpdatePhase.Ready, ready.Phase);
        Assert.True(File.Exists(ready.DownloadPath));
        Assert.Equal(sha, ready.ExpectedSha256);
        Assert.Equal(payload.Length, ready.BytesReceived);
        Assert.Contains("SHA-256", ready.Message);
    }

    [Fact]
    public async Task Store_UpToDate_AndFailedCheck_Transitions()
    {
        using var ws = new TempWorkspace("update-store-uptodate");
        string currentJson = ReleaseJson("v0.0.1", "Old", "", "https://github.com/mrsealhh/awaf/releases/tag/v0.0.1", []);
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(currentJson),
        });
        using var http = new HttpClient(handler);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: http, updateDirectory: ws.PathOf("u"));
        var snap = await store.CheckForUpdatesAsync(userInitiated: true);
        Assert.Equal(UpdatePhase.UpToDate, snap.Phase);
        Assert.Contains("已是最新版本", snap.Message);

        using var failingHttp = new HttpClient(new FakeHttpHandler(new()));
        using var failing = new AwafStore(persist: false, restoreSession: false, autoLoad: false, updateHttp: failingHttp, updateDirectory: ws.PathOf("u2"));
        var failed = await failing.CheckForUpdatesAsync(userInitiated: true);
        Assert.Equal(UpdatePhase.Failed, failed.Phase);
        Assert.NotEmpty(failed.Error ?? "");
        Assert.NotNull(failing.Notice.Peek());
    }

    [Fact]
    public void ParseLatestReleaseFromPageUrl_BuildsTagAndDeterministicAssetUrls()
    {
        var outcome = UpdateService.ParseLatestReleaseFromPageUrl(
            "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9", new Version(0, 20, 0));
        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal("v9.9.9", outcome.Release!.TagName);
        Assert.Equal("9.9.9", outcome.Release.VersionText);
        Assert.Equal("https://github.com/mrsealhh/awaf/releases/tag/v9.9.9", outcome.Release.HtmlUrl);
        Assert.Equal("https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe", outcome.Release.PortableAsset!.DownloadUrl);
        Assert.NotNull(outcome.Release.ChecksumsAsset);
        Assert.Null(outcome.Release.PortableAsset.Sha256);
        Assert.Contains("发现新版本", outcome.Message);

        Assert.False(UpdateService.ParseLatestReleaseFromPageUrl("https://example.com/releases/tag/v9.9.9", new Version(0, 20, 0), "api down").Succeeded);
        Assert.False(UpdateService.ParseLatestReleaseFromPageUrl("https://github.com/mrsealhh/awaf/releases", new Version(0, 20, 0), "api down").Succeeded);
        Assert.False(UpdateService.ParseLatestReleaseFromPageUrl("https://github.com/mrsealhh/awaf/releases/tag/not-a-version", new Version(0, 20, 0), "api down").Succeeded);
    }

    [Fact]
    public async Task FetchLatestAsync_FallsBackToReleasePage_WhenApiIsRateLimited_AndDownloadsViaSums()
    {
        using var ws = new TempWorkspace("update-fallback");
        byte[] payload = new byte[64_000];
        new Random(11).NextBytes(payload);
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string tagUrl = "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9";
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string sumsUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/SHA256SUMS.txt";
        var handler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.Forbidden);
                r.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
                return r;
            },
            ["https://github.com/mrsealhh/awaf/releases/latest"] = () =>
            {
                var r = new HttpResponseMessage(HttpStatusCode.Redirect);
                r.Headers.Location = new Uri(tagUrl);
                return r;
            },
            [tagUrl] = () => FakeHttpHandler.Text("ok"),
            [sumsUrl] = () => FakeHttpHandler.Bytes(Encoding.UTF8.GetBytes($"{sha}  Awaf.exe\n")),
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
        });
        using var http = new HttpClient(handler);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false,
            updateHttp: http, updateDirectory: ws.PathOf("updates"));
        var checkedSnap = await store.CheckForUpdatesAsync(userInitiated: true);
        Assert.Equal(UpdatePhase.Available, checkedSnap.Phase);
        Assert.Equal("9.9.9", checkedSnap.Latest!.VersionText);
        var ready = await store.StartUpdateDownloadAsync();
        Assert.Equal(UpdatePhase.Ready, ready.Phase);
        Assert.Equal(sha, ready.ExpectedSha256);
        Assert.True(File.Exists(ready.DownloadPath));
        Assert.Contains("https://api.github.com/repos/mrsealhh/awaf/releases/latest", handler.Requests);
        Assert.Contains("https://github.com/mrsealhh/awaf/releases/latest", handler.Requests);
        Assert.Contains(tagUrl, handler.Requests);
        Assert.Contains(sumsUrl, handler.Requests);
    }

    [Fact]
    public async Task FetchLatestAsync_ReturnsFailure_WhenApiAndReleasePageFail()
    {
        using var http = new HttpClient(new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () =>
                new HttpResponseMessage(HttpStatusCode.Forbidden),
            ["https://github.com/mrsealhh/awaf/releases/latest"] = () =>
                new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        }));
        var outcome = await UpdateService.FetchLatestAsync(http, new Version(0, 20, 0));
        Assert.False(outcome.Succeeded);
        Assert.NotEmpty(outcome.Message);
    }

    [Fact]
    public async Task Store_RetriesWithDirectClient_WhenProxyClientFailsSslCheckAndDownload()
    {
        using var ws = new TempWorkspace("update-direct-fallback");
        byte[] payload = new byte[32_000];
        new Random(13).NextBytes(payload);
        string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload));
        string assetUrl = "https://github.com/mrsealhh/awaf/releases/download/v9.9.9/Awaf.exe";
        string json = ReleaseJson("v9.9.9", "Awaf v9.9.9", "notes", "https://github.com/mrsealhh/awaf/releases/tag/v9.9.9",
            [("Awaf.exe", payload.Length, assetUrl, "sha256:" + sha)]);
        var proxyHandler = new ThrowingHandler();
        var directHandler = new FakeHttpHandler(new()
        {
            ["https://api.github.com/repos/mrsealhh/awaf/releases/latest"] = () => FakeHttpHandler.Text(json),
            [assetUrl] = () => FakeHttpHandler.Bytes(payload),
        });
        using var proxyHttp = new HttpClient(proxyHandler);
        using var directHttp = new HttpClient(directHandler);
        using var store = new AwafStore(persist: false, restoreSession: false, autoLoad: false,
            updateHttp: proxyHttp, updateDirectHttp: directHttp, updateDirectory: ws.PathOf("updates"));

        var snap = await store.CheckForUpdatesAsync(userInitiated: true);
        Assert.Equal(UpdatePhase.Available, snap.Phase);
        Assert.Equal("9.9.9", snap.Latest!.VersionText);
        Assert.NotEmpty(proxyHandler.Requests);
        Assert.Contains("https://api.github.com/repos/mrsealhh/awaf/releases/latest", directHandler.Requests);

        var ready = await store.StartUpdateDownloadAsync();
        Assert.Equal(UpdatePhase.Ready, ready.Phase);
        Assert.Equal(sha, ready.ExpectedSha256);
        Assert.True(File.Exists(ready.DownloadPath));
        Assert.Contains(assetUrl, directHandler.Requests);
    }

    static ReleaseInfo MakeRelease(string tag, string assetUrl, string? sha, long size, string? sumsUrl = null)
    {
        UpdateService.TryParseVersion(tag, out var version);
        var assets = new List<UpdateAsset> { new("Awaf.exe", size, assetUrl, sha) };
        if (sumsUrl is not null) assets.Add(new UpdateAsset("SHA256SUMS.txt", 100, sumsUrl, null));
        return new ReleaseInfo(tag, version, "Awaf " + tag, "Notes", $"https://github.com/mrsealhh/awaf/releases/tag/{tag}", "2026-12-21T00:00:00Z", assets);
    }

    static string ReleaseJson(string tag, string name, string body, string htmlUrl,
        (string Name, long Size, string Url, string? Digest)[] assets, bool draft = false, bool prerelease = false)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("tag_name", tag);
            w.WriteString("name", name);
            w.WriteString("body", body);
            w.WriteString("html_url", htmlUrl);
            w.WriteString("published_at", "2026-12-21T08:00:00Z");
            w.WriteBoolean("draft", draft);
            w.WriteBoolean("prerelease", prerelease);
            w.WriteStartArray("assets");
            foreach (var a in assets)
            {
                w.WriteStartObject();
                w.WriteString("name", a.Name);
                w.WriteNumber("size", a.Size);
                w.WriteString("browser_download_url", a.Url);
                if (a.Digest is null) w.WriteNull("digest"); else w.WriteString("digest", a.Digest);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    sealed class InlineProgress(Action<UpdateDownloadProgress> report) : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value) => report(value);
    }
}

internal sealed class ThrowingHandler : HttpMessageHandler
{
    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Requests.Add(request.RequestUri?.AbsoluteUri ?? "");
        throw new HttpRequestException("The SSL connection could not be established, see inner exception.");
    }
}

internal sealed class FakeHttpHandler : HttpMessageHandler
{
    readonly Dictionary<string, Func<HttpResponseMessage>> _routes;
    public FakeHttpHandler(Dictionary<string, Func<HttpResponseMessage>> routes) => _routes = routes;
    public List<string> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string url = request.RequestUri?.AbsoluteUri ?? "";
        Requests.Add(url);
        if (_routes.TryGetValue(url, out var factory)) return Task.FromResult(factory());
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    public static HttpResponseMessage Text(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    public static HttpResponseMessage Bytes(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
}
