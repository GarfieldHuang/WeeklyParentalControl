namespace ParentalControl.Core.Models;

/// <summary>Limits that apply on one day of the week.</summary>
public sealed class DayLimit
{
    /// <summary>A schedule ending at this time stays open until midnight.</summary>
    public static readonly TimeOnly EndOfDay = new(23, 59);

    public DayOfWeek Day { get; set; }

    /// <summary>Allowed minutes; 0 means the user may not log in on this day.</summary>
    public int DailyMinutes { get; set; }

    public TimeOnly ScheduleStart { get; set; }
    public TimeOnly ScheduleEnd { get; set; }

    public bool IsWithinSchedule(TimeOnly time) =>
        time >= ScheduleStart && (ScheduleEnd >= EndOfDay || time < ScheduleEnd);
}
