using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Awaf.Core;

public sealed record UpdateAsset(string Name, long Size, string DownloadUrl, string? Sha256);

public sealed record ReleaseInfo(
    string TagName,
    Version Version,
    string Name,
    string Body,
    string HtmlUrl,
    string PublishedAt,
    IReadOnlyList<UpdateAsset> Assets)
{
    public string VersionText => Version.ToString(3);
    public UpdateAsset? PortableAsset => Assets.FirstOrDefault(a => string.Equals(a.Name, "Awaf.exe", StringComparison.OrdinalIgnoreCase));
    public UpdateAsset? ChecksumsAsset => Assets.FirstOrDefault(a => string.Equals(a.Name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
}

public sealed record UpdateCheckOutcome(bool Succeeded, ReleaseInfo? Release, string Message);

public sealed record UpdateDownloadProgress(long BytesReceived, long TotalBytes)
{
    public double Fraction => TotalBytes > 0 ? Math.Clamp((double)BytesReceived / TotalBytes, 0, 1) : 0;
}

public enum UpdateDownloadStatus { Succeeded, Canceled, Failed }

public sealed record UpdateDownloadResult(UpdateDownloadStatus Status, string? FilePath, string? Sha256, long Bytes, string Message)
{
    public static UpdateDownloadResult Fail(string message) => new(UpdateDownloadStatus.Failed, null, null, 0, message);
}

/// <summary>
/// GitHub Releases auto-update primitives: release metadata parsing, version comparison, checksum extraction,
/// secure download with SHA-256 verification and self-replacement helpers. No network call happens unless the
/// user/auto-check explicitly asks for it.
/// </summary>
public static class UpdateService
{
    public const string RepoOwner = "mrsealhh";
    public const string RepoName = "awaf";
    public const string RepositoryUrl = "https://github.com/mrsealhh/awaf";
    public const string ReleasesPageUrl = "https://github.com/mrsealhh/awaf/releases";
    public const string LatestReleasePageUrl = "https://github.com/mrsealhh/awaf/releases/latest";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/mrsealhh/awaf/releases/latest";
    public const string PagesUrl = "https://mrsealhh.github.io/awaf/";
    public const string PortableAssetName = "Awaf.exe";
    public const long MaxUpdateBytes = 160L * 1024 * 1024;

    public static Version Normalize(Version version) => new(
        Math.Max(0, version.Major), Math.Max(0, version.Minor), Math.Max(0, Math.Max(0, version.Build)));

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        string value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        int cut = value.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) value = value[..cut];
        string[] parts = value.Split('.');
        if (parts.Length is < 2 or > 3) return false;
        var numbers = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return false;
        }
        version = new Version(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public static int CompareVersions(Version left, Version right) => Normalize(left).CompareTo(Normalize(right));

    public static bool IsNewer(ReleaseInfo release, Version current) => CompareVersions(release.Version, current) > 0;

    public static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        ConfigureClientHeaders(client);
        return client;
    }

    /// <summary>
    /// Direct HTTPS client bypassing system/environment proxies. Used only as a fallback when the proxy-configured
    /// client fails TLS/transport during GitHub update checks or asset downloads (a broken local proxy otherwise
    /// makes in-app updates impossible even though direct HTTPS works).
    /// </summary>
    public static HttpClient CreateDirectHttpClient()
    {
        var handler = new HttpClientHandler { UseProxy = false };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
        ConfigureClientHeaders(client);
        return client;
    }

    static void ConfigureClientHeaders(HttpClient client)
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Awaf-Updater/1.0");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public static async Task<UpdateCheckOutcome> FetchLatestAsync(HttpClient http, Version current, CancellationToken ct = default)
    {
        string apiFailure;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Forbidden &&
                response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) &&
                string.Equals(remaining.FirstOrDefault(), "0", StringComparison.Ordinal))
            {
                apiFailure = Awaf.Core.Loc.T("GitHub API 请求频率受限，请稍后重试，或打开发布页面手动下载。");
            }
            else if (response.StatusCode == HttpStatusCode.NotFound)
            {
                apiFailure = Awaf.Core.Loc.T("尚未在 GitHub 找到公开版本，请稍后再试。");
            }
            else if (!response.IsSuccessStatusCode)
            {
                apiFailure = Awaf.Core.Loc.T($"GitHub 返回 HTTP {(int)response.StatusCode}，请稍后重试。");
            }
            else
            {
                string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                return ParseLatestRelease(json, current);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            apiFailure = Awaf.Core.Loc.T("连接 GitHub 超时，请检查网络后重试。");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            apiFailure = Awaf.Core.Loc.T("无法连接 GitHub：") + ex.Message;
        }
        catch (Exception ex)
        {
            apiFailure = Awaf.Core.Loc.T("检查更新失败：") + ex.Message;
        }

        // GitHub's unauthenticated API is rate-limited and some proxies intermittently fail API TLS;
        // the public /releases/latest redirect does not use the API and exposes the same stable tag.
        return await FetchLatestViaReleasePageAsync(http, current, apiFailure, ct).ConfigureAwait(false);
    }

    static async Task<UpdateCheckOutcome> FetchLatestViaReleasePageAsync(
        HttpClient http, Version current, string apiFailure, CancellationToken ct)
    {
        try
        {
            Uri currentUri = new(LatestReleasePageUrl);
            for (int hop = 0; hop < 5; hop++)
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
                request.Headers.Accept.Clear();
                request.Headers.Accept.ParseAdd("text/html");
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                int code = (int)response.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308)
                {
                    Uri? location = response.Headers.Location;
                    if (location is null) break;
                    currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    continue;
                }
                if (!response.IsSuccessStatusCode) break;
                Uri finalUri = response.RequestMessage?.RequestUri ?? currentUri;
                return ParseLatestReleaseFromPageUrl(finalUri.ToString(), current, apiFailure);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
        }
        return new UpdateCheckOutcome(false, null, apiFailure);
    }

    /// <summary>
    /// Fallback metadata parser for the public <c>/releases/latest</c> redirect (no GitHub API and no API rate limit).
    /// Builds deterministic download/SHA256SUMS URLs under the redirected tag.
    /// </summary>
    public static UpdateCheckOutcome ParseLatestReleaseFromPageUrl(string pageUrl, Version current, string? fallbackError = null)
    {
        if (!Uri.TryCreate((pageUrl ?? "").Trim(), UriKind.Absolute, out Uri? uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            return new UpdateCheckOutcome(false, null, fallbackError ?? Awaf.Core.Loc.T("发布页面地址无效。"));

        const string marker = "/releases/tag/";
        int index = uri.AbsolutePath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return new UpdateCheckOutcome(false, null, fallbackError ?? Awaf.Core.Loc.T("无法从发布页面解析版本标签。"));
        string tag = uri.AbsolutePath[(index + marker.Length)..].Trim('/');
        int slash = tag.IndexOf('/');
        if (slash >= 0) tag = tag[..slash];
        tag = Uri.UnescapeDataString(tag);
        if (!TryParseVersion(tag, out Version version))
            return new UpdateCheckOutcome(false, null, fallbackError ?? Awaf.Core.Loc.T($"无法解析版本标签“{tag}”。"));

        string escapedTag = Uri.EscapeDataString(tag);
        string baseUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases/download/{escapedTag}/";
        var assets = new List<UpdateAsset>
        {
            new(PortableAssetName, 0, baseUrl + PortableAssetName, null),
            new("SHA256SUMS.txt", 0, baseUrl + "SHA256SUMS.txt", null),
        };
        var release = new ReleaseInfo(
            tag, version, "Awaf " + tag, "",
            $"https://github.com/{RepoOwner}/{RepoName}/releases/tag/{escapedTag}", "", assets);
        string message = IsNewer(release, current)
            ? Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}")
            : Awaf.Core.Loc.T($"已是最新版 v{Normalize(current).ToString(3)}");
        return new UpdateCheckOutcome(true, release, message);
    }

    /// <summary>Parses the GitHub "latest release" JSON payload (drafts/prereleases are rejected).</summary>
    public static UpdateCheckOutcome ParseLatestRelease(string json, Version current)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("GitHub 返回了无法识别的版本信息。"));
            if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
                return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("最新发布仍是草稿，暂不可更新。"));
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
                return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("最新发布是预发布版本，当前更新通道只接受稳定版。"));

            string tag = GetString(root, "tag_name");
            if (!TryParseVersion(tag, out Version version))
                return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T($"无法解析版本标签“{tag}”。"));

            var assets = new List<UpdateAsset>();
            if (root.TryGetProperty("assets", out var assetArray) && assetArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assetArray.EnumerateArray())
                {
                    string name = GetString(item, "name");
                    string url = GetString(item, "browser_download_url");
                    if (name.Length == 0 || url.Length == 0) continue;
                    long size = item.TryGetProperty("size", out var s) && s.TryGetInt64(out long parsed) ? parsed : 0;
                    string? sha = null;
                    if (item.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String)
                    {
                        string? raw = digest.GetString();
                        if (!string.IsNullOrWhiteSpace(raw) && raw.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                            sha = raw["sha256:".Length..].Trim().ToUpperInvariant();
                    }
                    assets.Add(new UpdateAsset(name, size, url, sha));
                }
            }

            var release = new ReleaseInfo(
                tag, version, GetString(root, "name"), GetString(root, "body"), GetString(root, "html_url"),
                GetString(root, "published_at"), assets);

            string message = IsNewer(release, current)
                ? Awaf.Core.Loc.T($"发现新版本 v{release.VersionText}")
                : Awaf.Core.Loc.T($"已是最新版本 v{Normalize(current).ToString(3)}");
            return new UpdateCheckOutcome(true, release, message);
        }
        catch (JsonException ex)
        {
            return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("解析 GitHub 版本信息失败：") + ex.Message);
        }
        catch (Exception ex)
        {
            return new UpdateCheckOutcome(false, null, Awaf.Core.Loc.T("读取版本信息失败：") + ex.Message);
        }
    }

    static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    /// <summary>Extracts the SHA-256 for an asset from a "HASH  filename" SHA256SUMS.txt file.</summary>
    public static bool TryExtractSha256FromSums(string? sumsText, string assetName, out string sha256)
    {
        sha256 = "";
        if (string.IsNullOrWhiteSpace(sumsText)) return false;
        foreach (string raw in sumsText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            int split = line.IndexOfAny([' ', '\t']);
            if (split <= 0) continue;
            string hash = line[..split].Trim();
            string name = line[(split + 1)..].Trim().TrimStart('*');
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;
            if (!string.Equals(name, assetName, StringComparison.OrdinalIgnoreCase)) continue;
            sha256 = hash.ToUpperInvariant();
            return true;
        }
        return false;
    }

    public static async Task<UpdateDownloadResult> DownloadPortableAssetAsync(
        HttpClient http,
        ReleaseInfo release,
        string updatesDirectory,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        string? partPath = null;
        try
        {
            var asset = release.PortableAsset;
            if (asset is null) return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("该版本没有附带 Awaf.exe 便携更新包，请前往 GitHub Releases 手动下载。"));
            if (asset.Size > MaxUpdateBytes) return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("更新包体积超出安全上限，已拒绝下载。"));
            if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out var assetUri) || assetUri.Scheme != Uri.UriSchemeHttps)
                return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("更新包下载地址不是 HTTPS，已拒绝下载。"));

            string? expectedSha = string.IsNullOrWhiteSpace(asset.Sha256) ? null : asset.Sha256!.ToUpperInvariant();
            if (expectedSha is null && release.ChecksumsAsset is { } sumsAsset && Uri.TryCreate(sumsAsset.DownloadUrl, UriKind.Absolute, out var sumsUri) && sumsUri.Scheme == Uri.UriSchemeHttps)
            {
                using var sumsResponse = await http.GetAsync(sumsUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (sumsResponse.IsSuccessStatusCode)
                {
                    string sums = await sumsResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    if (TryExtractSha256FromSums(sums, asset.Name, out string parsed)) expectedSha = parsed;
                }
            }
            if (expectedSha is null || expectedSha.Length != 64)
                return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("发布资产缺少 SHA-256 校验信息，已拒绝自动更新。请前往 GitHub Releases 手动下载。"));

            Directory.CreateDirectory(updatesDirectory);
            string finalPath = Path.Combine(updatesDirectory, $"Awaf-{release.VersionText}.exe");
            partPath = finalPath + ".part";
            try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }

            using var response = await http.GetAsync(assetUri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return UpdateDownloadResult.Fail(Awaf.Core.Loc.T($"下载更新包失败：GitHub 返回 HTTP {(int)response.StatusCode}。"));
            long total = response.Content.Headers.ContentLength ?? asset.Size;
            if (total > MaxUpdateBytes) return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("更新包体积超出安全上限，已拒绝下载。"));

            long received = 0;
            long lastReported = 0;
            using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            using (var target = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
            {
                byte[] buffer = new byte[64 * 1024];
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    received += read;
                    if (received > MaxUpdateBytes) return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("更新包体积超出安全上限，已中止下载。"));
                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    if (received - lastReported >= 64 * 1024 || received == total)
                    {
                        lastReported = received;
                        progress?.Report(new UpdateDownloadProgress(received, total));
                    }
                }
                await target.FlushAsync(ct).ConfigureAwait(false);
            }
            progress?.Report(new UpdateDownloadProgress(received, total));
            if (received == 0) return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("下载到的更新包为空。"));

            string actual = await ComputeFileSha256Async(partPath, ct).ConfigureAwait(false);
            if (!string.Equals(actual, expectedSha, StringComparison.OrdinalIgnoreCase))
                return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("SHA-256 校验失败，已删除下载的更新包。"));
            File.Move(partPath, finalPath, overwrite: true);
            partPath = null;
            return new UpdateDownloadResult(UpdateDownloadStatus.Succeeded, finalPath, actual, received,
                Awaf.Core.Loc.T($"已下载 v{release.VersionText} 并通过 SHA-256 校验。"));
        }
        catch (OperationCanceledException)
        {
            return new UpdateDownloadResult(UpdateDownloadStatus.Canceled, null, null, 0, Awaf.Core.Loc.T("已取消下载。"));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("下载更新包失败：") + ex.Message);
        }
        catch (Exception ex)
        {
            return UpdateDownloadResult.Fail(Awaf.Core.Loc.T("准备更新失败：") + ex.Message);
        }
        finally
        {
            if (partPath is not null)
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
            }
        }
    }

    public static async Task<string> ComputeFileSha256Async(string path, CancellationToken ct = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, useAsync: true);
        byte[] hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    public static string ComputeFileSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static bool IsAllowedExternalUrl(string? url, out Uri uri)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri!)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        return string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(uri.Host, "mrsealhh.github.io", StringComparison.OrdinalIgnoreCase);
    }
}
