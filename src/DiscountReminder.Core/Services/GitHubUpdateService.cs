using System.Net.Http;
using System.Text.Json;

namespace DiscountReminder.Core.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string LatestTag,
    string ReleaseUrl,
    string? InstallerDownloadUrl,
    string? InstallerFileName,
    string? ApiAssetUrl = null,
    bool IsPrereleaseOrDraft = false);

public sealed class GitHubUpdateService
{
    private const string RepoApiUrl = "https://api.github.com/repos/Riba007Z/WishPal";
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Riba007Z/WishPal/releases/latest";
    private const string AllReleasesApiUrl = "https://api.github.com/repos/Riba007Z/WishPal/releases?per_page=20";
    private readonly HttpClient _httpClient;

    public GitHubUpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<bool> VerifyRepoMaintainerAsync(string githubToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(githubToken))
        {
            return false;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            using var req = new HttpRequestMessage(HttpMethod.Get, RepoApiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "WishPal-App");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {githubToken.Trim()}");

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return false;
            }

            var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return ParseRepoMaintainerPermissionJson(json);
        }
        catch
        {
            return false;
        }
    }

    public static bool ParseRepoMaintainerPermissionJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("permissions", out var perms) || perms.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var isAdmin = perms.TryGetProperty("admin", out var aEl) && aEl.ValueKind == JsonValueKind.True;
            var isMaintain = perms.TryGetProperty("maintain", out var mEl) && mEl.ValueKind == JsonValueKind.True;
            var isPush = perms.TryGetProperty("push", out var pEl) && pEl.ValueKind == JsonValueKind.True;
            return isAdmin || isMaintain || isPush;
        }
        catch
        {
            return false;
        }
    }

    public async Task<UpdateCheckResult?> CheckForUpdateAsync(
        Version currentVersion,
        bool includeOwnerPreviews = false,
        string? githubToken = null,
        CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));

            if (includeOwnerPreviews && !string.IsNullOrWhiteSpace(githubToken))
            {
                var verified = await VerifyRepoMaintainerAsync(githubToken, timeoutCts.Token);
                if (!verified)
                {
                    return null;
                }

                using var previewReq = new HttpRequestMessage(HttpMethod.Get, AllReleasesApiUrl);
                previewReq.Headers.TryAddWithoutValidation("User-Agent", "WishPal-App");
                previewReq.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                previewReq.Headers.TryAddWithoutValidation("Authorization", $"Bearer {githubToken.Trim()}");

                using var previewResp = await _httpClient.SendAsync(previewReq, timeoutCts.Token);
                if (!previewResp.IsSuccessStatusCode)
                {
                    return null;
                }

                var listJson = await previewResp.Content.ReadAsStringAsync(timeoutCts.Token);
                return ParseReleasesListJson(listJson, currentVersion);
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "WishPal-App");
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using var resp = await _httpClient.SendAsync(req, timeoutCts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
            return ParseLatestReleaseJson(json, currentVersion);
        }
        catch
        {
            return null;
        }
    }

    public static UpdateCheckResult? ParseReleasesListJson(string json, Version currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var normalizedCurrent = new Version(
                Math.Max(0, currentVersion.Major),
                Math.Max(0, currentVersion.Minor),
                Math.Max(0, currentVersion.Build));

            UpdateCheckResult? best = null;
            Version? bestVersion = null;
            var bestHasSetup = false;

            foreach (var release in doc.RootElement.EnumerateArray())
            {
                var parsed = ParseSingleReleaseElement(release, normalizedCurrent, isOwnerChannel: true);
                if (parsed is null)
                {
                    continue;
                }

                var ver = TryParseTagVersion(parsed.LatestTag);
                if (ver is null)
                {
                    continue;
                }

                var hasSetup = !string.IsNullOrWhiteSpace(parsed.InstallerDownloadUrl) || !string.IsNullOrWhiteSpace(parsed.ApiAssetUrl);
                if (best is null
                    || (hasSetup && !bestHasSetup)
                    || (hasSetup == bestHasSetup && ver > bestVersion)
                    || (hasSetup == bestHasSetup && ver == bestVersion && parsed.IsPrereleaseOrDraft && !best.IsPrereleaseOrDraft))
                {
                    best = parsed;
                    bestVersion = ver;
                    bestHasSetup = hasSetup;
                }
            }

            return best;
        }
        catch
        {
            return null;
        }
    }

    public static UpdateCheckResult? ParseLatestReleaseJson(string json, Version currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var normalizedCurrent = new Version(
                Math.Max(0, currentVersion.Major),
                Math.Max(0, currentVersion.Minor),
                Math.Max(0, currentVersion.Build));
            return ParseSingleReleaseElement(doc.RootElement, normalizedCurrent, isOwnerChannel: false);
        }
        catch
        {
            return null;
        }
    }

    private static UpdateCheckResult? ParseSingleReleaseElement(JsonElement root, Version normalizedCurrent, bool isOwnerChannel)
    {
        var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString()?.Trim() : null;
        var htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString()?.Trim() : null;
        if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(htmlUrl))
        {
            return null;
        }

        var latestVersion = TryParseTagVersion(tag);
        if (latestVersion is null)
        {
            return null;
        }

        var isDraft = root.TryGetProperty("draft", out var draftEl) && draftEl.ValueKind == JsonValueKind.True;
        var isPrerelease = root.TryGetProperty("prerelease", out var preEl) && preEl.ValueKind == JsonValueKind.True;
        var isPreview = isDraft || isPrerelease;

        string? installerUrl = null;
        string? installerName = null;
        string? apiAssetUrl = null;
        if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsEl.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                var apiUrl = asset.TryGetProperty("url", out var aEl) ? aEl.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name)
                    && name.Contains("Setup", StringComparison.OrdinalIgnoreCase)
                    && !name.Contains("Web-Setup", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && (!string.IsNullOrWhiteSpace(dl) || !string.IsNullOrWhiteSpace(apiUrl)))
                {
                    installerName = name;
                    installerUrl = dl;
                    apiAssetUrl = apiUrl;
                    break;
                }
            }
        }

        var isAvailable = latestVersion > normalizedCurrent
            || (isOwnerChannel && isPreview && latestVersion == normalizedCurrent);

        return new UpdateCheckResult(
            IsUpdateAvailable: isAvailable,
            LatestTag: tag,
            ReleaseUrl: htmlUrl,
            InstallerDownloadUrl: installerUrl,
            InstallerFileName: installerName,
            ApiAssetUrl: apiAssetUrl,
            IsPrereleaseOrDraft: isPreview);
    }

    public async Task<string?> DownloadInstallerAsync(
        string downloadUrl,
        string fileName,
        IProgress<double>? progress = null,
        CancellationToken ct = default,
        string? githubToken = null,
        string? apiAssetUrl = null)
    {
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "DiscountReminder-Updates");
            Directory.CreateDirectory(dir);
            var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "WishPal-Setup.exe" : fileName);
            var destPath = Path.Combine(dir, safeName);

            var useAuthenticatedAsset = !string.IsNullOrWhiteSpace(githubToken) && !string.IsNullOrWhiteSpace(apiAssetUrl);
            var targetUrl = useAuthenticatedAsset ? apiAssetUrl! : downloadUrl;

            using var req = new HttpRequestMessage(HttpMethod.Get, targetUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "WishPal-App");
            if (useAuthenticatedAsset)
            {
                req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {githubToken!.Trim()}");
                req.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
            }

            using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var totalBytes = resp.Content.Headers.ContentLength;
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            await using var file = File.Create(destPath);

            var buffer = new byte[81920];
            long totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                totalRead += read;
                if (totalBytes.HasValue && totalBytes.Value > 0)
                {
                    progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes.Value, 0, 100));
                }
            }

            progress?.Report(100);
            return destPath;
        }
        catch
        {
            return null;
        }
    }

    public static Version? TryParseTagVersion(string tag)
    {
        var clean = tag.Trim().TrimStart('v', 'V');
        var dashIdx = clean.IndexOf('-');
        if (dashIdx > 0)
        {
            clean = clean[..dashIdx];
        }

        if (!Version.TryParse(clean, out var parsed))
        {
            return null;
        }

        return new Version(
            Math.Max(0, parsed.Major),
            Math.Max(0, parsed.Minor),
            Math.Max(0, parsed.Build));
    }
}
