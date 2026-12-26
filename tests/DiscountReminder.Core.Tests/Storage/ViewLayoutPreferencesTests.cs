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

        await _repo.SaveStorePagePreviewStateAsync(expanded: false, height: 1500);
        var clampedHigh = await _repo.GetSettingsAsync();
        Assert.False(clampedHigh.StorePagePreviewExpanded);
        Assert.Equal(1100, clampedHigh.StorePagePreviewHeight);

        await _repo.SaveStorePagePreviewStateAsync(expanded: true, height: 510);
        var roundTrip = await _repo.GetSettingsAsync();
        Assert.True(roundTrip.StorePagePreviewExpanded);
        Assert.Equal(510, roundTrip.StorePagePreviewHeight);
    }

    [Fact]
    public async Task Repository_SaveStorePagePreviewOptions_PersistsAndClampsValues()
    {
        var defaults = await _repo.GetSettingsAsync();
        Assert.Equal("16:10", defaults.StorePagePreviewAspectRatio);
        Assert.Equal(100, defaults.StorePagePreviewZoomPercent);
        Assert.Equal(2, defaults.StorePagePreviewIdleMinutes);
        Assert.True(defaults.StorePagePreviewMuted);

        await _repo.SaveStorePagePreviewOptionsAsync("invalid", zoomPercent: 250, idleMinutes: 120, muted: false);
        var clampedHigh = await _repo.GetSettingsAsync();
        Assert.Equal("16:10", clampedHigh.StorePagePreviewAspectRatio);
        Assert.Equal(150, clampedHigh.StorePagePreviewZoomPercent);
        Assert.Equal(60, clampedHigh.StorePagePreviewIdleMinutes);
        Assert.False(clampedHigh.StorePagePreviewMuted);

        await _repo.SaveStorePagePreviewOptionsAsync("16:9", zoomPercent: 20, idleMinutes: -5, muted: true);
        var clampedLow = await _repo.GetSettingsAsync();
        Assert.Equal("16:9", clampedLow.StorePagePreviewAspectRatio);
        Assert.Equal(50, clampedLow.StorePagePreviewZoomPercent);
        Assert.Equal(0, clampedLow.StorePagePreviewIdleMinutes);
        Assert.True(clampedLow.StorePagePreviewMuted);

        await _repo.SaveStorePagePreviewOptionsAsync("Full", zoomPercent: 85, idleMinutes: 5, muted: false);
        var roundTrip = await _repo.GetSettingsAsync();
        Assert.Equal("Full", roundTrip.StorePagePreviewAspectRatio);
        Assert.Equal(85, roundTrip.StorePagePreviewZoomPercent);
        Assert.Equal(5, roundTrip.StorePagePreviewIdleMinutes);
        Assert.False(roundTrip.StorePagePreviewMuted);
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
