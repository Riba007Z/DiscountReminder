using Microsoft.Data.Sqlite;

namespace DiscountReminder.Core.Storage;

public static class DatabaseInitializer
{
    public static void Initialize(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (!string.IsNullOrWhiteSpace(builder.DataSource) && builder.DataSource != ":memory:")
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(builder.DataSource));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;

            CREATE TABLE IF NOT EXISTS tracked_items (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                shop_id TEXT NOT NULL,
                external_id TEXT NOT NULL,
                url TEXT NOT NULL,
                title TEXT NOT NULL,
                image_url TEXT NULL,
                currency TEXT NOT NULL DEFAULT 'EUR',
                current_price_cents INTEGER NULL,
                original_price_cents INTEGER NULL,
                discount_percent INTEGER NULL,
                lowest_price_cents INTEGER NULL,
                last_notified_price_cents INTEGER NULL,
                last_checked_utc TEXT NULL,
                last_error TEXT NULL,
                created_utc TEXT NOT NULL,
                category TEXT NOT NULL DEFAULT 'All',
                UNIQUE(shop_id, external_id)
            );

            CREATE TABLE IF NOT EXISTS price_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                recorded_date TEXT NOT NULL,
                price_cents INTEGER NOT NULL,
                original_price_cents INTEGER NULL,
                recorded_utc TEXT NOT NULL,
                UNIQUE(item_id, recorded_date),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS notifications (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                kind TEXT NOT NULL,
                old_price_cents INTEGER NOT NULL,
                new_price_cents INTEGER NOT NULL,
                discount_percent INTEGER NULL,
                is_read INTEGER NOT NULL DEFAULT 0,
                created_utc TEXT NOT NULL,
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS item_groups (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL UNIQUE,
                created_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS item_group_memberships (
                item_id INTEGER NOT NULL,
                group_id INTEGER NOT NULL,
                PRIMARY KEY (item_id, group_id),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE,
                FOREIGN KEY (group_id) REFERENCES item_groups(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS tracked_item_sources (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                item_id INTEGER NOT NULL,
                source_name TEXT NOT NULL,
                url TEXT NOT NULL,
                color_hex TEXT NOT NULL,
                currency TEXT NOT NULL DEFAULT 'EUR',
                current_price_cents INTEGER NULL,
                last_checked_utc TEXT NULL,
                created_utc TEXT NOT NULL,
                UNIQUE(item_id, url),
                FOREIGN KEY (item_id) REFERENCES tracked_items(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS source_price_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                source_id INTEGER NOT NULL,
                recorded_date TEXT NOT NULL,
                price_cents INTEGER NOT NULL,
                recorded_utc TEXT NOT NULL,
                UNIQUE(source_id, recorded_date),
                FOREIGN KEY (source_id) REFERENCES tracked_item_sources(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS app_settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('check_interval_hours', '24');
            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('theme', 'System');
            INSERT OR IGNORE INTO app_settings (key, value) VALUES ('historical_low_only', 'false');
            """;
        cmd.ExecuteNonQuery();

        EnsureColumnExists(connection, "tracked_items", "category", "TEXT NOT NULL DEFAULT 'All'");
        EnsureColumnExists(connection, "tracked_items", "is_favorite", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(connection, "tracked_items", "group_id", "INTEGER NULL");
        EnsureColumnExists(connection, "tracked_items", "target_price_cents", "INTEGER NULL");
        EnsureColumnExists(connection, "tracked_items", "priority", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(connection, "tracked_items", "notes", "TEXT NULL");
        EnsureColumnExists(connection, "tracked_items", "ean", "TEXT NULL");
        EnsureColumnExists(connection, "tracked_items", "is_muted", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(connection, "tracked_items", "is_in_stock", "INTEGER NOT NULL DEFAULT 1");
        EnsureColumnExists(connection, "tracked_items", "sort_order", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(connection, "item_groups", "exclude_from_total", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumnExists(connection, "item_groups", "color_hex", "TEXT NOT NULL DEFAULT '#60A5FA'");
        EnsureColumnExists(connection, "item_groups", "sort_order", "INTEGER NOT NULL DEFAULT 0");

        // Migrate any legacy single group_id assignments into many-to-many item_group_memberships
        using var migrate = connection.CreateCommand();
        migrate.CommandText = """
            INSERT OR IGNORE INTO item_group_memberships (item_id, group_id)
            SELECT id, group_id FROM tracked_items WHERE group_id IS NOT NULL;
            """;
        migrate.ExecuteNonQuery();
    }

    private static void EnsureColumnExists(SqliteConnection connection, string table, string column, string definition)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"PRAGMA table_info({table});";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
        alter.ExecuteNonQuery();
    }
}
