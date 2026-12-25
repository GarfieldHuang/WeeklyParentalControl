using ParentalControl.Core.Models;

namespace ParentalControl.Core;

public enum AccessDecision
{
    Allowed,
    LimitReached,
    OutsideSchedule
}

public static class AccessPolicy
{
    /// <summary>Decides whether a restricted user may be logged in at <paramref name="now"/>.</summary>
    public static AccessDecision Evaluate(LimitConfig config, DateTime now, int minutesUsedToday)
    {
        var limit = config.ForDay(now.DayOfWeek);

        if (minutesUsedToday >= limit.DailyMinutes)
            return AccessDecision.LimitReached;

        return limit.IsWithinSchedule(TimeOnly.FromDateTime(now))
            ? AccessDecision.Allowed
            : AccessDecision.OutsideSchedule;
    }
}
