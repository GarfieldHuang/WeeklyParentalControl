using System.Globalization;
using ParentalControl.Core.Models;

namespace ParentalControl.Core.Data;

public static class LimitRepository
{
    public static LimitConfig? GetByUserId(int userId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT day_of_week, daily_minutes, schedule_start, schedule_end
            FROM weekly_limits WHERE user_id = @userId
            """;
        cmd.Parameters.AddWithValue("@userId", userId);

        var config = new LimitConfig { UserId = userId };
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            config.Days.Add(new DayLimit
            {
                Day = (DayOfWeek)reader.GetInt32(0),
                DailyMinutes = reader.GetInt32(1),
                ScheduleStart = TimeOnly.Parse(reader.GetString(2), CultureInfo.InvariantCulture),
                ScheduleEnd = TimeOnly.Parse(reader.GetString(3), CultureInfo.InvariantCulture)
            });
        }

        return config.Days.Count == 0 ? null : config;
    }

    public static void Upsert(LimitConfig config)
    {
        if (config.Days.Count != 7 || config.Days.Select(d => d.Day).Distinct().Count() != 7)
            throw new ArgumentException("Limits must cover each day of the week exactly once.", nameof(config));

        using var connection = DatabaseManager.CreateConnection();
        using var transaction = connection.BeginTransaction();

        foreach (var day in config.Days)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT INTO weekly_limits (user_id, day_of_week, daily_minutes, schedule_start, schedule_end)
                VALUES (@userId, @day, @dailyMinutes, @start, @end)
                ON CONFLICT(user_id, day_of_week) DO UPDATE SET
                    daily_minutes = excluded.daily_minutes,
                    schedule_start = excluded.schedule_start,
                    schedule_end = excluded.schedule_end
                """;
            cmd.Parameters.AddWithValue("@userId", config.UserId);
            cmd.Parameters.AddWithValue("@day", (int)day.Day);
            cmd.Parameters.AddWithValue("@dailyMinutes", day.DailyMinutes);
            cmd.Parameters.AddWithValue("@start", day.ScheduleStart.ToString("HH:mm", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@end", day.ScheduleEnd.ToString("HH:mm", CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public static void Delete(int userId)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "DELETE FROM weekly_limits WHERE user_id = @userId";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.ExecuteNonQuery();
    }
}
