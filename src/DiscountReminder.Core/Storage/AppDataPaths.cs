using Microsoft.Data.Sqlite;

namespace DiscountReminder.Core.Storage;

public static class AppDataPaths
{
    public const string CurrentFolderName = "WishPal";
    public const string LegacyFolderName = "DiscountReminder";

    private static readonly object InitLock = new();
    private static string? _resolvedDataDirectory;

    public static string DataDirectory => EnsureInitialized();

    public static string DatabasePath => Path.Combine(DataDirectory, "prices.db");
    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");
    public static string IconsDirectory => Path.Combine(DataDirectory, "Icons");
    public static string WebView2ProfileDirectory => Path.Combine(DataDirectory, "WebView2Profile");
    public static string OwnerPreviewCredentialPath => Path.Combine(DataDirectory, "owner-preview.dat");
    public static string AffiliatesConfigPath => Path.Combine(DataDirectory, "affiliates.json");
    public static string IntegrationsConfigPath => Path.Combine(DataDirectory, "integrations.json");

    public static string EnsureInitialized(string? localAppDataRoot = null)
    {
        if (localAppDataRoot is not null)
        {
            return MigrateAndResolve(localAppDataRoot);
        }

        lock (InitLock)
        {
            if (_resolvedDataDirectory is not null)
            {
                return _resolvedDataDirectory;
            }

            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            _resolvedDataDirectory = MigrateAndResolve(root);
            return _resolvedDataDirectory;
        }
    }

    private static string MigrateAndResolve(string localAppDataRoot)
    {
        var legacyDir = Path.Combine(localAppDataRoot, LegacyFolderName);
        var targetDir = Path.Combine(localAppDataRoot, CurrentFolderName);

        if (!Directory.Exists(legacyDir))
        {
            Directory.CreateDirectory(targetDir);
            return targetDir;
        }

        Directory.CreateDirectory(targetDir);

        var legacyDb = Path.Combine(legacyDir, "prices.db");
        var targetDb = Path.Combine(targetDir, "prices.db");
        var migratedDb = false;

        if (File.Exists(legacyDb) && !File.Exists(targetDb))
        {
            var tmpDb = targetDb + ".migrating";
            var copiedWal = false;
            var copiedShm = false;

            try
            {
                File.Copy(legacyDb, tmpDb, overwrite: true);

                var legacyLength = new FileInfo(legacyDb).Length;
                var tmpLength = new FileInfo(tmpDb).Length;
                if (tmpLength != legacyLength)
                {
                    throw new IOException($"Database copy length mismatch ({tmpLength} != {legacyLength}).");
                }

                var legacyWal = legacyDb + "-wal";
                if (File.Exists(legacyWal))
                {
                    File.Copy(legacyWal, targetDb + "-wal", overwrite: true);
                    copiedWal = true;
                }

                var legacyShm = legacyDb + "-shm";
                if (File.Exists(legacyShm))
                {
                    try
                    {
                        File.Copy(legacyShm, targetDb + "-shm", overwrite: true);
                        copiedShm = true;
                    }
                    catch (IOException)
                    {
                        // SQLite recreates -shm automatically if locked or unavailable.
                    }
                }

                File.Move(tmpDb, targetDb, overwrite: false);

                if (!ValidateSqliteDatabase(targetDb))
                {
                    throw new InvalidDataException("Migrated SQLite database failed PRAGMA quick_check.");
                }

                migratedDb = true;
            }
            catch
            {
                SqliteConnection.ClearAllPools();
                TryDeleteFile(tmpDb);
                TryDeleteFile(targetDb);
                if (copiedWal)
                {
                    TryDeleteFile(targetDb + "-wal");
                }

                if (copiedShm)
                {
                    TryDeleteFile(targetDb + "-shm");
                }

                TryDeleteFile(targetDb + "-wal");
                TryDeleteFile(targetDb + "-shm");

                // Fall back to legacyDir so original user data remains completely untouched.
                return legacyDir;
            }
        }

        CopyIfMissing(legacyDir, targetDir, "owner-preview.dat");
        CopyIfMissing(legacyDir, targetDir, "affiliates.json");
        CopyIfMissing(legacyDir, targetDir, "integrations.json");

        var legacyLogsDir = Path.Combine(legacyDir, "logs");
        var targetLogsDir = Path.Combine(targetDir, "logs");
        if (Directory.Exists(legacyLogsDir))
        {
            CopyIfMissing(legacyLogsDir, targetLogsDir, "app.log");
            CopyIfMissing(legacyLogsDir, targetLogsDir, "app.prev.log");
        }

        if (migratedDb || !File.Exists(legacyDb))
        {
            TryDeleteDirectory(legacyDir);
        }

        return targetDir;
    }

    private static bool ValidateSqliteDatabase(string dbPath)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        try
        {
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var result = cmd.ExecuteScalar()?.ToString();
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            conn.Close();
            SqliteConnection.ClearPool(conn);
        }
    }

    private static void CopyIfMissing(string sourceDir, string targetDir, string fileName)
    {
        try
        {
            var sourcePath = Path.Combine(sourceDir, fileName);
            var targetPath = Path.Combine(targetDir, fileName);
            if (!File.Exists(sourcePath) || File.Exists(targetPath))
            {
                return;
            }

            Directory.CreateDirectory(targetDir);
            File.Copy(sourcePath, targetPath, overwrite: false);
        }
        catch
        {
            // Best-effort copy for optional files.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Ignore locked cache files or leftover directory entries.
        }
    }
}
