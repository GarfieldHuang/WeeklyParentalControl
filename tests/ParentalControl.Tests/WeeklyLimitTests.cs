using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using ParentalControl.Admin.ViewModels;
using ParentalControl.Admin.Views;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Platform;
using ParentalControl.Service;
using Xunit;

namespace ParentalControl.Tests;

// One class, so the tests run one at a time: they share DatabaseManager.DataDirectory.
public sealed class WeeklyLimitTests : IDisposable
{
    private static readonly DateTime Monday = new(2026, 12, 21);
    private readonly string _dir = Directory.CreateTempSubdirectory("pc-tests-").FullName;

    public WeeklyLimitTests() => DatabaseManager.DataDirectory = _dir;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, true);
    }

    // Monday = 10 min, Tuesday = 20 ... Sunday = 70, each with its own start hour.
    private static LimitConfig Week(int userId = 0) => new()
    {
        UserId = userId,
        Days = LimitConfig.WeekDays.Select((d, i) => new DayLimit
        {
            Day = d,
            DailyMinutes = (i + 1) * 10,
            ScheduleStart = new TimeOnly(8 + i, 0),
            ScheduleEnd = new TimeOnly(20, 0)
        }).ToList()
    };

    [Fact]
    public void Each_day_uses_its_own_minutes_and_schedule()
    {
        for (var i = 0; i < 7; i++)
        {
            var date = Monday.AddDays(i);
            var limit = (i + 1) * 10;
            Assert.Equal(AccessDecision.Allowed, AccessPolicy.Evaluate(Week(), date.AddHours(8 + i), limit - 1));
            Assert.Equal(AccessDecision.LimitReached, AccessPolicy.Evaluate(Week(), date.AddHours(8 + i), limit));
            Assert.Equal(AccessDecision.OutsideSchedule,
                AccessPolicy.Evaluate(Week(), date.AddHours(8 + i).AddSeconds(-1), 0));
            Assert.Equal(AccessDecision.OutsideSchedule, AccessPolicy.Evaluate(Week(), date.AddHours(20), 0));
        }
    }

    [Fact]
    public void Zero_minutes_and_missing_days_are_blocked()
    {
        var week = Week();
        week.Days[0].DailyMinutes = 0;
        week.Days.RemoveAt(1);
        Assert.Equal(AccessDecision.LimitReached, AccessPolicy.Evaluate(week, Monday.AddHours(12), 0));
        Assert.Equal(AccessDecision.LimitReached, AccessPolicy.Evaluate(week, Monday.AddDays(1).AddHours(12), 0));
    }

    [Fact]
    public void End_of_day_lasts_until_midnight()
    {
        var week = Week();
        week.Days[0].ScheduleEnd = DayLimit.EndOfDay;
        Assert.Equal(AccessDecision.Allowed, AccessPolicy.Evaluate(week, Monday.AddDays(1).AddSeconds(-1), 0));
    }

    [Fact]
    public void Limits_round_trip_per_user()
    {
        DatabaseManager.Initialize();
        var a = UserRepository.Upsert("S-1", "a", true);
        var b = UserRepository.Upsert("S-2", "b", false);
        LimitRepository.Upsert(Week(a.Id));

        var changed = Week(a.Id);
        changed.Days[6].DailyMinutes = 300;
        LimitRepository.Upsert(changed);

        var loaded = LimitRepository.GetByUserId(a.Id)!;
        Assert.Equal(7, loaded.Days.Count);
        Assert.Equal(10, loaded.ForDay(DayOfWeek.Monday).DailyMinutes);
        Assert.Equal(300, loaded.ForDay(DayOfWeek.Sunday).DailyMinutes);
        Assert.Equal(new TimeOnly(14, 0), loaded.ForDay(DayOfWeek.Sunday).ScheduleStart);
        Assert.Null(LimitRepository.GetByUserId(b.Id));

        Assert.Throws<ArgumentException>(() => LimitRepository.Upsert(new LimitConfig { UserId = a.Id }));
    }

    [Fact]
    public void Old_single_limit_is_copied_to_all_days_once()
    {
        DatabaseManager.Initialize();
        var user = UserRepository.Upsert("S-1", "a", true);
        Execute($"""
            CREATE TABLE limits (user_id INTEGER PRIMARY KEY, daily_minutes INTEGER NOT NULL,
                schedule_start TEXT NOT NULL, schedule_end TEXT NOT NULL,
                FOREIGN KEY (user_id) REFERENCES users(id));
            INSERT INTO limits VALUES ({user.Id}, 90, '09:00', '21:00');
            """);

        DatabaseManager.Initialize();
        var migrated = LimitRepository.GetByUserId(user.Id)!;
        Assert.Equal(7, migrated.Days.Count);
        Assert.All(migrated.Days, d => Assert.Equal((90, new TimeOnly(9, 0), new TimeOnly(21, 0)),
            (d.DailyMinutes, d.ScheduleStart, d.ScheduleEnd)));

        LimitRepository.Delete(user.Id);
        DatabaseManager.Initialize();
        Assert.Null(LimitRepository.GetByUserId(user.Id));
    }

    [Fact]
    public void Deleting_a_user_with_limits_and_usage_works()
    {
        DatabaseManager.Initialize();
        var user = UserRepository.Upsert("S-1", "a", true);
        LimitRepository.Upsert(Week(user.Id));
        UsageRepository.AddMinutes(user.Id, new DateOnly(2026, 12, 21), 5);

        // Shows why the dependent rows must be removed first.
        Assert.Throws<SqliteException>(() => Execute("DELETE FROM users WHERE sid = 'S-1'"));

        UserRepository.DeleteBySid("S-1");
        Assert.Null(UserRepository.GetBySid("S-1"));
        Assert.Null(LimitRepository.GetByUserId(user.Id));
    }

    [Theory]
    [InlineData("0", "08:00", "22:00", true)]
    [InlineData("1440", "0:00", "24:00", true)]
    [InlineData("1441", "08:00", "22:00", false)]
    [InlineData("-1", "08:00", "22:00", false)]
    [InlineData("abc", "08:00", "22:00", false)]
    [InlineData("", "08:00", "22:00", false)]
    [InlineData("60", "22:00", "08:00", false)]
    [InlineData("60", "8", "22:00", false)]
    public void Row_input_is_validated(string minutes, string start, string end, bool valid)
    {
        var row = new DayLimitRow(DayOfWeek.Friday) { Minutes = minutes, Start = start, End = end };
        var parsed = row.TryParse(out var error);
        Assert.Equal(valid, parsed is not null);
        if (!valid) Assert.StartsWith("Friday:", error);
    }

    [Theory]
    [InlineData(0, 1, true)]    // active, unlocked
    [InlineData(0, 0, false)]   // active, locked
    [InlineData(4, 1, false)]   // switched to another account
    [InlineData(4, 0, false)]
    [InlineData(0, -1, true)]   // lock state unknown: keep counting
    public void Session_is_in_use_only_when_active_and_unlocked(int state, int flags, bool expected) =>
        Assert.Equal(expected, SessionManager.IsInUse((NativeMethods.WTS_CONNECTSTATE_CLASS)state, flags));

    [Fact]
    public void Time_is_not_charged_while_switched_away_or_locked()
    {
        DatabaseManager.Initialize();
        var user = UserRepository.Upsert("S-1", "a", true);
        var tracker = new SessionTracker(new Serilog.LoggerConfiguration().CreateLogger());
        var start = Monday.AddHours(12);
        const int session = 987654;
        tracker.Track(new ActiveSession(session, "S-1", "a", start));

        int Used() => UsageRepository.GetUsage(user.Id, DateOnly.FromDateTime(start))?.MinutesUsed ?? 0;
        void Tick(int from, int to, bool inUse)
        {
            for (var m = from; m <= to; m++) tracker.TickAllSessions(start.AddMinutes(m), _ => inUse);
        }

        Tick(1, 3, true);
        Assert.Equal(3, Used());
        Tick(4, 30, false);
        Assert.Equal(3, Used());
        Tick(31, 32, true); // the 27 paused minutes are not charged afterwards
        Assert.Equal(5, Used());
    }

    [Fact]
    public void Detail_page_shows_seven_days_and_copies_monday()
    {
        DatabaseManager.Initialize();
        var user = UserRepository.Upsert("S-1-5-21-1-2-3-1001", "child", true);
        LimitRepository.Upsert(Week(user.Id));

        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new ParentalControl.Admin.App();
                app.InitializeComponent();
                var vm = new UserDetailViewModel(UserRow.FromDatabase(user), [], () => { });
                vm.LoadAll();
                Assert.Equal(["10", "20", "30", "40", "50", "60", "70"], vm.Days.Select(d => d.Minutes));

                Render(new UserDetailView { DataContext = vm });

                vm.CopyMondayToWeekdaysCommand.Execute(null);
                Assert.Equal(["10", "10", "10", "10", "10", "60", "70"], vm.Days.Select(d => d.Minutes));
                vm.CopyMondayToAllCommand.Execute(null);
                Assert.All(vm.Days, d => Assert.Equal("10", d.Minutes));
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    // Set PC_UI_SNAPSHOT to a .png path to keep the rendered page.
    private static void Render(FrameworkElement view)
    {
        var size = new Size(1100, 850);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();

        var bitmap = new RenderTargetBitmap(1100, 850, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen()) dc.DrawRectangle(Brushes.White, null, new Rect(size));
        bitmap.Render(background);
        bitmap.Render(view);

        if (Environment.GetEnvironmentVariable("PC_UI_SNAPSHOT") is not { Length: > 0 } path) return;
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void Execute(string sql)
    {
        using var connection = DatabaseManager.CreateConnection();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
