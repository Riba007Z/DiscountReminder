using DiscountReminder.Core.Models;
using DiscountReminder.Core.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiscountReminder.Core.Tests.Storage;

public sealed class AppDataPathsTests : IDisposable
{
    private readonly string _tempRoot;

    public AppDataPathsTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"wishpal-appdata-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    [Fact]
    public void EnsureInitialized_FreshInstall_CreatesWishPalDirectoryOnly()
    {
        var resolved = AppDataPaths.EnsureInitialized(_tempRoot);
        var expected = Path.Combine(_tempRoot, AppDataPaths.CurrentFolderName);
        var legacy = Path.Combine(_tempRoot, AppDataPaths.LegacyFolderName);

        Assert.Equal(expected, resolved);
        Assert.True(Directory.Exists(expected));
        Assert.False(Directory.Exists(legacy));
    }

    [Fact]
    public async Task EnsureInitialized_LegacyDataWithWalAndConfig_MigratesAllAndCleansLegacy()
    {
        var legacyDir = Path.Combine(_tempRoot, AppDataPaths.LegacyFolderName);
        var legacyLogsDir = Path.Combine(legacyDir, "logs");
        Directory.CreateDirectory(legacyLogsDir);

        var legacyDbPath = Path.Combine(legacyDir, "prices.db");
        var legacyCs = $"Data Source={legacyDbPath}";
        DatabaseInitializer.Initialize(legacyCs);
        var legacyRepo = new DiscountRepository(legacyCs);

        var now = DateTimeOffset.UtcNow;
        await legacyRepo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "B09XS7JWHH", "https://www.amazon.de/dp/B09XS7JWHH",
            "Sony WH-1000XM5", null, "EUR",
            27900, 34900, 20, 27900, null, now, null, now));

        SqliteConnection.ClearAllPools();

        await File.WriteAllBytesAsync(Path.Combine(legacyDir, "owner-preview.dat"), [1, 2, 3, 4]);
        await File.WriteAllTextAsync(Path.Combine(legacyDir, "affiliates.json"), "{\"test\":true}");
        await File.WriteAllTextAsync(Path.Combine(legacyDir, "integrations.json"), "{\"feeds\":[]}");
        await File.WriteAllTextAsync(Path.Combine(legacyLogsDir, "app.log"), "legacy log entry");

        var resolved = AppDataPaths.EnsureInitialized(_tempRoot);
        var targetDir = Path.Combine(_tempRoot, AppDataPaths.CurrentFolderName);

        Assert.Equal(targetDir, resolved);
        Assert.True(File.Exists(Path.Combine(targetDir, "prices.db")));
        Assert.True(File.Exists(Path.Combine(targetDir, "owner-preview.dat")));
        Assert.True(File.Exists(Path.Combine(targetDir, "affiliates.json")));
        Assert.True(File.Exists(Path.Combine(targetDir, "integrations.json")));
        Assert.True(File.Exists(Path.Combine(targetDir, "logs", "app.log")));
        Assert.False(Directory.Exists(legacyDir));

        var migratedRepo = new DiscountRepository($"Data Source={Path.Combine(targetDir, "prices.db")}");
        var loaded = await migratedRepo.GetItemByExternalIdAsync("amazon.de", "B09XS7JWHH");
        Assert.NotNull(loaded);
        Assert.Equal("Sony WH-1000XM5", loaded!.Title);
        Assert.Equal(27900, loaded.CurrentPriceCents);
    }

    [Fact]
    public async Task EnsureInitialized_AlreadyMigrated_DoesNotOverwriteTargetAndCopiesMissingConfig()
    {
        var legacyDir = Path.Combine(_tempRoot, AppDataPaths.LegacyFolderName);
        var targetDir = Path.Combine(_tempRoot, AppDataPaths.CurrentFolderName);
        Directory.CreateDirectory(legacyDir);
        Directory.CreateDirectory(targetDir);

        var legacyDbPath = Path.Combine(legacyDir, "prices.db");
        var targetDbPath = Path.Combine(targetDir, "prices.db");

        DatabaseInitializer.Initialize($"Data Source={legacyDbPath}");
        DatabaseInitializer.Initialize($"Data Source={targetDbPath}");

        var now = DateTimeOffset.UtcNow;
        var legacyRepo = new DiscountRepository($"Data Source={legacyDbPath}");
        await legacyRepo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "LEGACY0001", "https://www.amazon.de/dp/LEGACY0001",
            "Legacy Product", null, "EUR", 1000, null, null, 1000, null, now, null, now));

        var targetRepo = new DiscountRepository($"Data Source={targetDbPath}");
        await targetRepo.InsertItemAsync(new TrackedItem(
            0, "amazon.de", "TARGET0001", "https://www.amazon.de/dp/TARGET0001",
            "Target Product", null, "EUR", 2000, null, null, 2000, null, now, null, now));

        SqliteConnection.ClearAllPools();

        await File.WriteAllBytesAsync(Path.Combine(legacyDir, "owner-preview.dat"), [9, 8, 7]);

        var resolved = AppDataPaths.EnsureInitialized(_tempRoot);

        Assert.Equal(targetDir, resolved);
        Assert.True(File.Exists(Path.Combine(targetDir, "owner-preview.dat")));
        Assert.Equal([9, 8, 7], await File.ReadAllBytesAsync(Path.Combine(targetDir, "owner-preview.dat")));

        var checkRepo = new DiscountRepository($"Data Source={targetDbPath}");
        Assert.NotNull(await checkRepo.GetItemByExternalIdAsync("amazon.de", "TARGET0001"));
        Assert.Null(await checkRepo.GetItemByExternalIdAsync("amazon.de", "LEGACY0001"));
        Assert.True(File.Exists(legacyDbPath));
    }

    [Fact]
    public async Task EnsureInitialized_CorruptLegacyDatabase_FallsBackToLegacyWithoutDataLoss()
    {
        var legacyDir = Path.Combine(_tempRoot, AppDataPaths.LegacyFolderName);
        var targetDir = Path.Combine(_tempRoot, AppDataPaths.CurrentFolderName);
        Directory.CreateDirectory(legacyDir);

        var legacyDbPath = Path.Combine(legacyDir, "prices.db");
        var corruptBytes = "this is not a valid sqlite database"u8.ToArray();
        await File.WriteAllBytesAsync(legacyDbPath, corruptBytes);

        var resolved = AppDataPaths.EnsureInitialized(_tempRoot);

        Assert.Equal(legacyDir, resolved);
        Assert.True(File.Exists(legacyDbPath));
        Assert.Equal(corruptBytes, await File.ReadAllBytesAsync(legacyDbPath));
        Assert.False(File.Exists(Path.Combine(targetDir, "prices.db")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
            // Ignore temp cleanup races on Windows.
        }
    }
}
