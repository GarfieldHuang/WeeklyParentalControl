using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Data.Sqlite;

namespace ParentalControl.Core.Data;

public static class DatabaseManager
{
    // Only tests change this.
    internal static string DataDirectory { get; set; } = @"C:\ProgramData\ParentalControl";
    private const string DatabaseFileName = "data.db";
    public const int RetentionDays = 30;

    public static string DatabasePath => Path.Combine(DataDirectory, DatabaseFileName);

    public static string ConnectionString => $"Data Source={DatabasePath}";

    public static void Initialize()
    {
        var dirInfo = new DirectoryInfo(DataDirectory);
        if (!dirInfo.Exists)
        {
            dirInfo.Create();
            var security = dirInfo.GetAccessControl();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            dirInfo.SetAccessControl(security);
        }

        using var connection = CreateConnection();

        using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA journal_mode=WAL;";
        pragmaCmd.ExecuteNonQuery();

        using var schemaCmd = connection.CreateCommand();
        schemaCmd.CommandText = """
            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                sid TEXT NOT NULL UNIQUE,
                username TEXT NOT NULL,
                is_restricted INTEGER NOT NULL DEFAULT 0
            );

            -- day_of_week follows System.DayOfWeek: 0 = Sunday ... 6 = Saturday
            CREATE TABLE IF NOT EXISTS weekly_limits (
                user_id INTEGER NOT NULL,
                day_of_week INTEGER NOT NULL CHECK (day_of_week BETWEEN 0 AND 6),
                daily_minutes INTEGER NOT NULL,
                schedule_start TEXT NOT NULL,
                schedule_end TEXT NOT NULL,
                PRIMARY KEY (user_id, day_of_week),
                FOREIGN KEY (user_id) REFERENCES users(id)
            );

            CREATE TABLE IF NOT EXISTS usage (
                user_id INTEGER NOT NULL,
                date TEXT NOT NULL,
                minutes_used INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (user_id, date),
                FOREIGN KEY (user_id) REFERENCES users(id)
            );

            CREATE TABLE IF NOT EXISTS events (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp TEXT NOT NULL,
                user_sid TEXT NOT NULL,
                event_type TEXT NOT NULL,
                details TEXT NOT NULL DEFAULT ''
            );

            CREATE INDEX IF NOT EXISTS idx_events_timestamp ON events (timestamp);
            CREATE INDEX IF NOT EXISTS idx_events_user_timestamp ON events (user_sid, timestamp);
            """;
        schemaCmd.ExecuteNonQuery();

        MigrateSingleDailyLimit(connection);
    }

    /// <summary>
    /// Versions before 1.1 stored one limit per user in "limits". Copy it to all seven days,
    /// then drop the old table so removed limits cannot come back.
    /// </summary>
    private static void MigrateSingleDailyLimit(SqliteConnection connection)
    {
        // Immediate transaction: the service and the admin UI may start at the same time.
        using var transaction = connection.BeginTransaction();

        using var existsCmd = connection.CreateCommand();
        existsCmd.Transaction = transaction;
        existsCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'limits'";
        if ((long)existsCmd.ExecuteScalar()! == 0) return;

        using var migrateCmd = connection.CreateCommand();
        migrateCmd.Transaction = transaction;
        migrateCmd.CommandText = """
            WITH RECURSIVE days(d) AS (SELECT 0 UNION ALL SELECT d + 1 FROM days WHERE d < 6)
            INSERT OR IGNORE INTO weekly_limits (user_id, day_of_week, daily_minutes, schedule_start, schedule_end)
            SELECT user_id, d, daily_minutes, schedule_start, schedule_end FROM limits CROSS JOIN days;

            DROP TABLE limits;
            """;
        migrateCmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public static SqliteConnection CreateConnection()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();

        using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA busy_timeout=5000;";
        pragmaCmd.ExecuteNonQuery();

        return connection;
    }
}
