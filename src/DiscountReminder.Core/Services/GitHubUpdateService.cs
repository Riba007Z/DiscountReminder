using System.Net.Http;
using System.Text.Json;

namespace DiscountReminder.Core.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string LatestTag,
    string ReleaseUrl,
    string? InstallerDownloadUrl,
    string? InstallerFileName);

public sealed class GitHubUpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Riba007Z/DiscountReminder/releases/latest";
    private readonly HttpClient _httpClient;

    public GitHubUpdateService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<UpdateCheckResult?> CheckForUpdateAsync(Version currentVersion, CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "DiscountReminder-App");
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

    public static UpdateCheckResult? ParseLatestReleaseJson(string json, Version currentVersion)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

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

            var normalizedCurrent = new Version(
                Math.Max(0, currentVersion.Major),
                Math.Max(0, currentVersion.Minor),
                Math.Max(0, currentVersion.Build));

            string? installerUrl = null;
            string? installerName = null;
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() : null;
                    var dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name)
                        && !string.IsNullOrWhiteSpace(dl)
                        && name.Contains("Setup", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerName = name;
                        installerUrl = dl;
                        break;
                    }
                }
            }

            return new UpdateCheckResult(
                IsUpdateAvailable: latestVersion > normalizedCurrent,
                LatestTag: tag,
                ReleaseUrl: htmlUrl,
                InstallerDownloadUrl: installerUrl,
                InstallerFileName: installerName);
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> DownloadInstallerAsync(
        string downloadUrl,
        string fileName,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "DiscountReminder-Updates");
            Directory.CreateDirectory(dir);
            var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(fileName) ? "DiscountReminder-Setup.exe" : fileName);
            var destPath = Path.Combine(dir, safeName);

            using var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", "DiscountReminder-App");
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
