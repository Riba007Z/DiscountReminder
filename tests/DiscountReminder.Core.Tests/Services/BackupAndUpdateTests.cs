using DiscountReminder.Core.Models;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class BackupAndUpdateTests : IDisposable
{
    private readonly string _srcDbPath;
    private readonly string _dstDbPath;
    private readonly DiscountRepository _srcRepo;
    private readonly DiscountRepository _dstRepo;

    public BackupAndUpdateTests()
    {
        _srcDbPath = Path.Combine(Path.GetTempPath(), $"dr-bak-src-{Guid.NewGuid():N}.db");
        _dstDbPath = Path.Combine(Path.GetTempPath(), $"dr-bak-dst-{Guid.NewGuid():N}.db");
        var srcCs = $"Data Source={_srcDbPath}";
        var dstCs = $"Data Source={_dstDbPath}";
        DatabaseInitializer.Initialize(srcCs);
        DatabaseInitializer.Initialize(dstCs);
        _srcRepo = new DiscountRepository(srcCs);
        _dstRepo = new DiscountRepository(dstCs);
    }

    [Fact]
    public void GitHubUpdateService_DetectsNewerVersionAndInstallerAsset()
    {
        const string json = """
            {
              "tag_name": "v1.5.0",
              "html_url": "https://github.com/Riba007Z/DiscountReminder/releases/tag/v1.5.0",
              "assets": [
                {
                  "name": "DiscountReminder-Setup-1.5.0.exe",
                  "browser_download_url": "https://github.com/Riba007Z/DiscountReminder/releases/download/v1.5.0/DiscountReminder-Setup-1.5.0.exe"
                },
                {
                  "name": "DiscountReminder.exe",
                  "browser_download_url": "https://github.com/Riba007Z/DiscountReminder/releases/download/v1.5.0/DiscountReminder.exe"
                }
              ]
            }
            """;

        var newer = GitHubUpdateService.ParseLatestReleaseJson(json, new Version(1, 4, 1));
        Assert.NotNull(newer);
        Assert.True(newer.IsUpdateAvailable);
        Assert.Equal("v1.5.0", newer.LatestTag);
        Assert.Equal("DiscountReminder-Setup-1.5.0.exe", newer.InstallerFileName);

        var same = GitHubUpdateService.ParseLatestReleaseJson(json, new Version(1, 5, 0));
        Assert.NotNull(same);
        Assert.False(same.IsUpdateAvailable);
    }

    [Fact]
    public void GitHubUpdateService_VerifiesMaintainerPermissionsAndSelectsDraftDesktopPreview()
    {
        Assert.True(GitHubUpdateService.ParseRepoMaintainerPermissionJson("""{"permissions":{"admin":true,"push":true,"pull":true}}"""));
        Assert.True(GitHubUpdateService.ParseRepoMaintainerPermissionJson("""{"permissions":{"admin":false,"maintain":true,"push":false}}"""));
        Assert.True(GitHubUpdateService.ParseRepoMaintainerPermissionJson("""{"permissions":{"admin":false,"maintain":false,"push":true}}"""));
        Assert.False(GitHubUpdateService.ParseRepoMaintainerPermissionJson("""{"permissions":{"admin":false,"maintain":false,"push":false,"pull":true}}"""));
        Assert.False(GitHubUpdateService.ParseRepoMaintainerPermissionJson("""{"full_name":"Riba007Z/WishPal"}"""));

        const string listJson = """
            [
              {
                "tag_name": "v0.8.0-preview-4",
                "html_url": "https://github.com/Riba007Z/WishPal/releases/tag/v0.8.0-preview-4",
                "draft": false,
                "prerelease": true,
                "assets": [
                  {
                    "name": "WishPal-Web-Setup-0.8.0-preview-4.exe",
                    "url": "https://api.github.com/repos/Riba007Z/WishPal/releases/assets/100",
                    "browser_download_url": "https://github.com/Riba007Z/WishPal/releases/download/v0.8.0-preview-4/WishPal-Web-Setup-0.8.0-preview-4.exe"
                  }
                ]
              },
              {
                "tag_name": "v0.8.0-preview-5",
                "html_url": "https://github.com/Riba007Z/WishPal/releases/tag/v0.8.0-preview-5",
                "draft": true,
                "prerelease": true,
                "assets": [
                  {
                    "name": "WishPal-Setup-0.8.0-preview-5.exe",
                    "url": "https://api.github.com/repos/Riba007Z/WishPal/releases/assets/200",
                    "browser_download_url": "https://github.com/Riba007Z/WishPal/releases/download/untagged/WishPal-Setup-0.8.0-preview-5.exe"
                  }
                ]
              },
              {
                "tag_name": "v0.7.7",
                "html_url": "https://github.com/Riba007Z/WishPal/releases/tag/v0.7.7",
                "draft": false,
                "prerelease": false,
                "assets": [
                  {
                    "name": "WishPal-Setup-0.7.7.exe",
                    "url": "https://api.github.com/repos/Riba007Z/WishPal/releases/assets/50",
                    "browser_download_url": "https://github.com/Riba007Z/WishPal/releases/download/v0.7.7/WishPal-Setup-0.7.7.exe"
                  }
                ]
              }
            ]
            """;

        var preview = GitHubUpdateService.ParseReleasesListJson(listJson, new Version(0, 7, 7));
        Assert.NotNull(preview);
        Assert.True(preview.IsUpdateAvailable);
        Assert.True(preview.IsPrereleaseOrDraft);
        Assert.Equal("v0.8.0-preview-5", preview.LatestTag);
        Assert.Equal("WishPal-Setup-0.8.0-preview-5.exe", preview.InstallerFileName);
        Assert.Equal("https://api.github.com/repos/Riba007Z/WishPal/releases/assets/200", preview.ApiAssetUrl);

        var sameMinorDraft = GitHubUpdateService.ParseReleasesListJson(listJson, new Version(0, 8, 0), "0.8.0-preview-1");
        Assert.NotNull(sameMinorDraft);
        Assert.True(sameMinorDraft.IsUpdateAvailable);

        var exactSamePreview = GitHubUpdateService.ParseReleasesListJson(listJson, new Version(0, 8, 0), "0.8.0-preview-5");
        Assert.NotNull(exactSamePreview);
        Assert.False(exactSamePreview.IsUpdateAvailable);

        var olderPreview = GitHubUpdateService.ParseReleasesListJson(listJson, new Version(0, 8, 0), "0.8.0-preview-4");
        Assert.NotNull(olderPreview);
        Assert.True(olderPreview.IsUpdateAvailable);

        const string stableAndPreviewJson = """
            [
              {
                "tag_name": "v0.8.0-preview-1",
                "html_url": "https://github.com/Riba007Z/WishPal/releases/tag/v0.8.0-preview-1",
                "draft": true,
                "prerelease": true,
                "assets": [
                  {
                    "name": "WishPal-Setup-0.8.0-preview-1.exe",
                    "url": "https://api.github.com/repos/Riba007Z/WishPal/releases/assets/1"
                  }
                ]
              },
              {
                "tag_name": "v0.8.0",
                "html_url": "https://github.com/Riba007Z/WishPal/releases/tag/v0.8.0",
                "draft": false,
                "prerelease": false,
                "assets": [
                  {
                    "name": "WishPal-Setup-0.8.0.exe",
                    "url": "https://api.github.com/repos/Riba007Z/WishPal/releases/assets/2"
                  }
                ]
              }
            ]
            """;

        var upgradeToStable = GitHubUpdateService.ParseReleasesListJson(stableAndPreviewJson, new Version(0, 8, 0), "0.8.0-preview-1");
        Assert.NotNull(upgradeToStable);
        Assert.True(upgradeToStable.IsUpdateAvailable);
        Assert.Equal("v0.8.0", upgradeToStable.LatestTag);

        var preview1From077 = GitHubUpdateService.ParseReleasesListJson(listJson, new Version(0, 7, 7), "0.7.7");
        Assert.NotNull(preview1From077);
        Assert.True(preview1From077.IsUpdateAvailable);
    }

    [Fact]
    public async Task BackupService_RoundTripPreservesTargetPriceGroupsHistoryAndSources()
    {
        var now = DateTimeOffset.UtcNow;
        var itemId = await _srcRepo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09BAK0001", "https://www.amazon.de/dp/B09BAK0001",
            "Elan Playmaker 101", null, "EUR", 54900, 59900, 8, 52000, null, now, null, now, ProductCategory.Sports));

        await _srcRepo.SetItemFavoriteAsync(itemId, true);
        await _srcRepo.SetItemTargetPriceAsync(itemId, 49900);
        await _srcRepo.SetItemPriorityAsync(itemId, 5);
        await _srcRepo.SetItemNotesAsync(itemId, "Size 178cm");
        await _srcRepo.UpsertDailyPriceAsync(itemId, new DateOnly(2026, 12, 16), 54900, 59900, now);

        var group = await _srcRepo.CreateGroupAsync("Ski Gear");
        await _srcRepo.SetGroupColorAsync(group.Id, "#F59E0B");
        await _srcRepo.SetGroupExcludeFromTotalAsync(group.Id, true);
        await _srcRepo.SetItemGroupMembershipAsync(itemId, group.Id, true);

        var group2 = await _srcRepo.CreateGroupAsync("Alpha Gear");
        await _srcRepo.SaveGroupsOrderAsync([group.Id, group2.Id]);

        var itemId2 = await _srcRepo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09BAK0002", "https://www.amazon.de/dp/B09BAK0002",
            "Second Item", null, "EUR", 2900, null, null, 2900, null, now, null, now, ProductCategory.Tech));
        await _srcRepo.SaveItemsOrderAsync([itemId2, itemId]);

        var src = await _srcRepo.AddOrUpdateItemSourceAsync(
            itemId, "xspo.de", "https://www.xspo.de/elan-playmaker-101", "#3B82F6", "EUR", 53900, now);
        await _srcRepo.UpsertSourceDailyPriceAsync(src.Id, new DateOnly(2026, 12, 16), 53900, now);

        var json = await BackupService.ExportJsonAsync(_srcRepo);
        var csv = await BackupService.ExportCsvAsync(_srcRepo);
        Assert.Contains("Elan Playmaker 101", csv);
        Assert.Contains("499.00", csv);
        Assert.Contains("Ski Gear", csv);

        var importRes = await BackupService.ImportJsonAsync(_dstRepo, json);
        Assert.Equal(2, importRes.ImportedItems);
        Assert.Equal(2, importRes.ImportedGroups);

        var restoredItems = await _dstRepo.GetAllItemsAsync();
        Assert.Equal(2, restoredItems.Count);
        var restored = restoredItems.Single(i => i.ExternalId == "B09BAK0001");
        var restored2 = restoredItems.Single(i => i.ExternalId == "B09BAK0002");
        Assert.True(restored.IsFavorite);
        Assert.Equal(49900, restored.TargetPriceCents);
        Assert.Equal(5, restored.Priority);
        Assert.Equal("#EF4444", restored.PriorityColorHex);
        Assert.Equal("Size 178cm", restored.Notes);
        Assert.True(restored2.SortOrder < restored.SortOrder);

        var restoredGroups = await _dstRepo.GetAllGroupsAsync();
        Assert.Equal(2, restoredGroups.Count);
        Assert.Equal("Ski Gear", restoredGroups[0].Name);
        Assert.Equal("#F59E0B", restoredGroups[0].ColorHex);
        Assert.True(restoredGroups[0].ExcludeFromTotal);
        Assert.Equal("Alpha Gear", restoredGroups[1].Name);

        var restoredMemberships = await _dstRepo.GetAllGroupMembershipsAsync();
        Assert.True(restoredMemberships.TryGetValue(restored.Id, out var gids));
        Assert.Contains(restoredGroups[0].Id, gids);
        Assert.False(restoredMemberships.ContainsKey(restored2.Id));

        var restoredHistory = await _dstRepo.GetPriceHistoryAsync(restored.Id);
        Assert.Single(restoredHistory);
        Assert.Equal(54900, restoredHistory[0].PriceCents);

        var restoredSources = await _dstRepo.GetItemSourcesAsync(restored.Id);
        Assert.Single(restoredSources);
        Assert.Equal("xspo.de", restoredSources[0].SourceName);
    }

    [Fact]
    public void PriceStatsCalculator_ComputesLowAverageHighAndDealVerdicts()
    {
        var now = DateTimeOffset.UtcNow;
        var baseItem = new TrackedItem(
            1, "amazon.de", "B09STAT001", "https://www.amazon.de/dp/B09STAT001",
            "Test Keyboard", null, "EUR", 8000, null, null, 8000, null, now, null, now);

        var history = new List<PricePoint>
        {
            new(1, 1, new DateOnly(2026, 12, 1), 10000, null, now),
            new(2, 1, new DateOnly(2026, 12, 10), 10000, null, now),
            new(3, 1, new DateOnly(2026, 12, 15), 8000, null, now)
        };

        var best = PriceStatsCalculator.Compute(baseItem, history, new DateOnly(2026, 12, 17));
        Assert.Equal(8000, best.AllTimeLowCents);
        Assert.Equal(10000, best.AllTimeHighCents);
        Assert.Equal(DealVerdictKind.BestPriceEver, best.Verdict);

        var overpriced = PriceStatsCalculator.Compute(baseItem with { CurrentPriceCents = 11000 }, history, new DateOnly(2026, 12, 17));
        Assert.Equal(DealVerdictKind.AboveAverage, overpriced.Verdict);
    }

    [Fact]
    public void MinDropThreshold_FiltersTinyDropsAndAllowsQualifyingDrops()
    {
        Assert.True(PriceCheckService.MeetsMinDropThreshold(10000, 9900, 0));   // Any drop
        Assert.False(PriceCheckService.MeetsMinDropThreshold(10000, 9500, 10)); // 5% < 10%
        Assert.True(PriceCheckService.MeetsMinDropThreshold(10000, 9000, 10));  // 10% >= 10%
        Assert.True(PriceCheckService.MeetsMinDropThreshold(10000, 8200, 15));  // 18% >= 15%
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_srcDbPath)) File.Delete(_srcDbPath);
        if (File.Exists(_dstDbPath)) File.Delete(_dstDbPath);
    }
}
