namespace DeskReminder.Core;

/// <summary>Computes recurring instants in the schedule's own time zone, independent of the host zone.</summary>
public static class Recurrence
{
    public static bool Matches(RecurringSchedule schedule, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule.Kind switch
        {
            RecurrenceKind.Daily => true,
            RecurrenceKind.Weekdays => date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
            RecurrenceKind.Weekly => schedule.WeeklyDay is { } day && date.DayOfWeek == day,
            RecurrenceKind.SelectedDays => schedule.Days is { } days && days.Contains(date.DayOfWeek),
            _ => throw new ArgumentOutOfRangeException(nameof(schedule), schedule.Kind, "Unknown recurrence kind."),
        };
    }

    /// <summary>The first instant strictly after <paramref name="afterUtc"/>.</summary>
    public static DateTimeOffset NextAfter(RecurringSchedule schedule, DateTimeOffset afterUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule.Kind == RecurrenceKind.Weekly && schedule.WeeklyDay is null)
            throw new ArgumentException("A weekly schedule needs a day of the week.", nameof(schedule));
        if (schedule.Kind == RecurrenceKind.SelectedDays && schedule.Days is not { Count: > 0 })
            throw new ArgumentException("A selected-days schedule needs at least one day.", nameof(schedule));

        // Start a day early: a gap shift or a large offset can move an instant across the local date line.
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(afterUtc, zone).DateTime).AddDays(-1);
        for (var i = 0; i < 16; i++, date = date.AddDays(1))
        {
            if (!Matches(schedule, date)) continue;
            var instant = TimeResolver.ResolveRecurring(date, schedule.TimeOfDay, zone);
            if (instant > afterUtc) return instant;
        }
        throw new InvalidOperationException("No recurrence instant found within 16 days.");
    }

    /// <summary>
    /// Instants in (<paramref name="afterUtc"/>, <paramref name="untilUtc"/>], in ascending order, with at most
    /// <paramref name="limit"/> results.
    /// </summary>
    public static IEnumerable<DateTimeOffset> Between(
        RecurringSchedule schedule, DateTimeOffset afterUtc, DateTimeOffset untilUtc, TimeZoneInfo zone, int limit = 10_000)
    {
        var cursor = afterUtc;
        for (var count = 0; count < limit; count++)
        {
            var next = NextAfter(schedule, cursor, zone);
            if (next > untilUtc) yield break;
            yield return next;
            cursor = next;
        }
    }
}
