using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ParentalControl.Core.Models;

namespace ParentalControl.Admin.ViewModels;

/// <summary>One editable row of the weekly limits table. Text is kept as typed until it is saved.</summary>
public partial class DayLimitRow : ObservableObject
{
    public DayOfWeek Day { get; }
    public string DayName => Day.ToString();
    public bool IsToday => DateTime.Now.DayOfWeek == Day;

    [ObservableProperty]
    private string _minutes = "120";

    [ObservableProperty]
    private string _start = "08:00";

    [ObservableProperty]
    private string _end = "22:00";

    public DayLimitRow(DayOfWeek day) => Day = day;

    public void Load(DayLimit limit)
    {
        Minutes = limit.DailyMinutes.ToString(CultureInfo.InvariantCulture);
        Start = limit.ScheduleStart.ToString("HH:mm", CultureInfo.InvariantCulture);
        End = limit.ScheduleEnd.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public void CopyFrom(DayLimitRow other)
    {
        Minutes = other.Minutes;
        Start = other.Start;
        End = other.End;
    }

    /// <summary>Returns the parsed limit, or null with a message naming the day and the problem.</summary>
    public DayLimit? TryParse(out string error)
    {
        error = "";

        if (!int.TryParse(Minutes, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes > 1440)
            error = $"{DayName}: minutes must be a whole number from 0 to 1440 (0 = not allowed that day).";
        else if (!TryParseTime(Start, out var start) || !TryParseTime(End, out var end))
            error = $"{DayName}: invalid time. Use HH:mm (e.g., 08:00).";
        else if (start >= end)
            error = $"{DayName}: schedule start must be before schedule end.";
        else
            return new DayLimit { Day = Day, DailyMinutes = minutes, ScheduleStart = start, ScheduleEnd = end };

        return null;
    }

    private static bool TryParseTime(string text, out TimeOnly time)
    {
        // TimeOnly cannot hold 24:00; 23:59 is treated as "until midnight".
        if (text.Trim() == "24:00")
        {
            time = DayLimit.EndOfDay;
            return true;
        }

        return TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out time);
    }
}
