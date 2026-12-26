using DiscountReminder.Core.Models;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Storage;

public sealed class ViewLayoutPreferencesTests : IDisposable
{
    private readonly string _dbPath;
    private readonly DiscountRepository _repo;

    public ViewLayoutPreferencesTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"wishpal_layout_test_{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(connectionString);
        _repo = new DiscountRepository(connectionString);
    }

    [Fact]
    public void Presets_SetExpectedStorePagePreviewDefaults()
    {
        Assert.False(ViewLayoutPreferences.Minimal.ShowStorePagePreview);
        Assert.Equal("Minimal", ViewLayoutPreferences.Minimal.ActiveTierName);

        Assert.True(ViewLayoutPreferences.Standard.ShowStorePagePreview);
        Assert.Equal("Standard", ViewLayoutPreferences.Standard.ActiveTierName);

        Assert.True(ViewLayoutPreferences.Advanced.ShowStorePagePreview);
        Assert.Equal("Advanced", ViewLayoutPreferences.Advanced.ActiveTierName);
    }

    [Fact]
    public void FromJson_LegacyPayloadWithoutShowStorePagePreview_DefaultsToTrue()
    {
        const string legacyJson = """
            {
              "ShowSidebarFilterBar": true,
              "ShowSidebarPriorityBars": false,
              "ShowBottomTotalFooter": true,
              "ShowPriorityPicker": false,
              "ShowTargetProgressBar": true,
              "ShowItemNotes": false,
              "ShowPriceStatsStrip": true,
              "ShowTargetAlertBar": true,
              "ShowGraphLegend": true,
              "ShowDailyHistoryLog": false,
              "ShowSidebarItemQuickActions": false,
              "ShowPriceGraph": true,
              "GraphTheme": "System"
            }
            """;

        var parsed = ViewLayoutPreferences.FromJson(legacyJson);

        Assert.True(parsed.ShowStorePagePreview);
        Assert.Equal("Standard", parsed.ActiveTierName);
    }

    [Fact]
    public async Task Repository_SaveStorePagePreviewState_PersistsAndClampsHeight()
    {
        var defaults = await _repo.GetSettingsAsync();
        Assert.False(defaults.StorePagePreviewExpanded);
        Assert.Equal(420, defaults.StorePagePreviewHeight);

        await _repo.SaveStorePagePreviewStateAsync(expanded: true, height: 120);
        var clampedLow = await _repo.GetSettingsAsync();
        Assert.True(clampedLow.StorePagePreviewExpanded);
        Assert.Equal(220, clampedLow.StorePagePreviewHeight);

        await _repo.SaveStorePagePreviewStateAsync(expanded: false, height: 999);
        var clampedHigh = await _repo.GetSettingsAsync();
        Assert.False(clampedHigh.StorePagePreviewExpanded);
        Assert.Equal(760, clampedHigh.StorePagePreviewHeight);

        await _repo.SaveStorePagePreviewStateAsync(expanded: true, height: 510);
        var roundTrip = await _repo.GetSettingsAsync();
        Assert.True(roundTrip.StorePagePreviewExpanded);
        Assert.Equal(510, roundTrip.StorePagePreviewHeight);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch
        {
            // Ignore temp cleanup races.
        }
    }
}
