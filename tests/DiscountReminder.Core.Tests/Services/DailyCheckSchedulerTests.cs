using DiscountReminder.Core.Models;
using DiscountReminder.Core.Scraping;
using DiscountReminder.Core.Services;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Services;

public sealed class DailyCheckSchedulerTests : IDisposable
{
    private readonly string _dbPath;
    private readonly DiscountRepository _repo;

    public DailyCheckSchedulerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"discount_reminder_sched_{Guid.NewGuid():N}.db");
        var cs = $"Data Source={_dbPath}";
        DatabaseInitializer.Initialize(cs);
        _repo = new DiscountRepository(cs);
    }

    [Fact]
    public async Task RunDueCheckNowAsync_TriggersCheckWithoutThrowing()
    {
        var checkService = new PriceCheckService(_repo, new ShopRegistry([]), new NoOpToastNotifier());
        using var scheduler = new DailyCheckScheduler(checkService, _repo);

        await scheduler.RunDueCheckNowAsync();
        scheduler.Reschedule();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath))
            File.Delete(_dbPath);
    }

    private sealed class NoOpToastNotifier : IToastNotifier
    {
        public void ShowPriceAlert(TrackedItem item, NotificationKind kind, int oldPriceCents, int newPriceCents, int? discountPercent) { }
    }
}
