namespace ParentalControl.Core.Models;

/// <summary>A user's limits for every day of the week.</summary>
public sealed class LimitConfig
{
    /// <summary>Days in display order, Monday first.</summary>
    public static readonly IReadOnlyList<DayOfWeek> WeekDays =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday
    ];

    public int UserId { get; set; }
    public List<DayLimit> Days { get; set; } = [];

    /// <summary>Limits for the given day. A day with no stored row is blocked, not unlimited.</summary>
    public DayLimit ForDay(DayOfWeek day) =>
        Days.FirstOrDefault(d => d.Day == day) ?? new DayLimit { Day = day, DailyMinutes = 0 };
}
