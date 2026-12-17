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
        await _srcRepo.SetItemGroupMembershipAsync(itemId, group.Id, true);

        var src = await _srcRepo.AddOrUpdateItemSourceAsync(
            itemId, "xspo.de", "https://www.xspo.de/elan-playmaker-101", "#3B82F6", "EUR", 53900, now);
        await _srcRepo.UpsertSourceDailyPriceAsync(src.Id, new DateOnly(2026, 12, 16), 53900, now);

        var json = await BackupService.ExportJsonAsync(_srcRepo);
        var csv = await BackupService.ExportCsvAsync(_srcRepo);
        Assert.Contains("Elan Playmaker 101", csv);
        Assert.Contains("499.00", csv);
        Assert.Contains("Ski Gear", csv);

        var importRes = await BackupService.ImportJsonAsync(_dstRepo, json);
        Assert.Equal(1, importRes.ImportedItems);
        Assert.Equal(1, importRes.ImportedGroups);

        var restoredItems = await _dstRepo.GetAllItemsAsync();
        Assert.Single(restoredItems);
        var restored = restoredItems[0];
        Assert.True(restored.IsFavorite);
        Assert.Equal(49900, restored.TargetPriceCents);
        Assert.Equal(5, restored.Priority);
        Assert.Equal("#EF4444", restored.PriorityColorHex);
        Assert.Equal("Size 178cm", restored.Notes);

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
