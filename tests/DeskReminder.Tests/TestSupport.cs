using DeskReminder.Core;

namespace DeskReminder.Tests;

/// <summary>A clock that can move forward or backward and report any local zone.</summary>
internal sealed class ManualClock(DateTimeOffset utcNow, TimeZoneInfo? localZone = null) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow.ToUniversalTime();
    public TimeZoneInfo Zone { get; set; } = localZone ?? TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => UtcNow;
    public override TimeZoneInfo LocalTimeZone => Zone;

    public void Advance(TimeSpan by) => UtcNow += by;
}

internal static class Zones
{
    // Windows IDs; .NET also accepts IANA IDs on Windows with ICU, but these always exist on Windows hosts.
    public static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
    public static readonly TimeZoneInfo Tokyo = TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time");
    public const string EasternId = "Eastern Standard Time";

    /// <summary>A UTC instant for an Eastern wall-clock time with an explicit offset (-5 EST, -4 EDT).</summary>
    public static DateTimeOffset EasternAt(int year, int month, int day, int hour, int minute, int offsetHours) =>
        new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.FromHours(offsetHours)).ToUniversalTime();
}

internal static class Drafts
{
    public static ReminderDraft OneTime(DateTimeOffset due, string title = "Call back") => new(title, null, new OneTimeSchedule(due));

    public static ReminderDraft Daily(int hour, int minute, string title = "Stretch") =>
        new(title, null, new RecurringSchedule(RecurrenceKind.Daily, new TimeOnly(hour, minute), Zones.EasternId));

    public static ReminderDraft Weekdays(int hour, int minute, string title = "Stand-up") =>
        new(title, null, new RecurringSchedule(RecurrenceKind.Weekdays, new TimeOnly(hour, minute), Zones.EasternId));

    public static ReminderDraft Weekly(DayOfWeek day, int hour, int minute, string title = "Timesheet") =>
        new(title, null, new RecurringSchedule(RecurrenceKind.Weekly, new TimeOnly(hour, minute), Zones.EasternId, day));
}
