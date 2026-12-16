using System.Globalization;
using DeskReminder.Core;

namespace DeskReminder.Windows;

/// <summary>User-facing text for times and schedules, in the host's local zone and culture.</summary>
internal static class Formatting
{
    public static string When(DateTimeOffset utc, TimeZoneInfo zone, DateTimeOffset nowUtc)
    {
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        var today = TimeZoneInfo.ConvertTime(nowUtc, zone).Date;
        var culture = CultureInfo.CurrentCulture;
        var time = local.ToString("t", culture);
        if (local.Date == today) return $"Today {time}";
        if (local.Date == today.AddDays(1)) return $"Tomorrow {time}";
        if (local.Date == today.AddDays(-1)) return $"Yesterday {time}";
        var monthDay = local.ToString(culture.DateTimeFormat.MonthDayPattern, culture);
        var year = local.Year != today.Year ? $" {local.Year}" : "";
        return $"{local.ToString("ddd", culture)} {monthDay}{year}, {time}";
    }

    public static string Relative(DateTimeOffset utc, DateTimeOffset nowUtc)
    {
        var span = utc - nowUtc;
        var future = span >= TimeSpan.Zero;
        span = span.Duration();
        string text;
        if (span < TimeSpan.FromMinutes(1)) text = "less than a minute";
        else if (span < TimeSpan.FromHours(1)) text = $"{(int)span.TotalMinutes} min";
        else if (span < TimeSpan.FromDays(1)) text = $"{(int)span.TotalHours} h {span.Minutes} min";
        else text = $"{(int)span.TotalDays} d {span.Hours} h";
        return future ? $"in {text}" : $"{text} ago";
    }

    public static string Schedule(Schedule schedule, TimeZoneInfo localZone)
    {
        switch (schedule)
        {
            case OneTimeSchedule:
                return "Once";
            case RecurringSchedule rec:
                var time = DateTime.Today.Add(rec.TimeOfDay.ToTimeSpan()).ToString("t", CultureInfo.CurrentCulture);
                var text = rec.Kind switch
                {
                    RecurrenceKind.Daily => $"Daily at {time}",
                    RecurrenceKind.Weekdays => $"Weekdays at {time}",
                    RecurrenceKind.Weekly => $"Every {CultureInfo.CurrentCulture.DateTimeFormat.GetDayName(rec.WeeklyDay ?? DayOfWeek.Monday)} at {time}",
                    RecurrenceKind.SelectedDays => $"{DayList(rec.EffectiveDays())} at {time}",
                    _ => "Repeats",
                };
                if (TimeResolver.TryFindZone(rec.TimeZoneId, out var zone) && zone!.Id != localZone.Id)
                    text += $" ({zone.StandardName})";
                return text;
            default:
                return "";
        }
    }

    /// <summary>The days of the week in the order the user's culture starts its week, for example "Mon, Wed, Fri".</summary>
    public static IReadOnlyList<DayOfWeek> WeekOrder()
    {
        var first = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        return Enumerable.Range(0, 7).Select(i => (DayOfWeek)((first + i) % 7)).ToArray();
    }

    public static string DayList(IReadOnlyList<DayOfWeek> days)
    {
        var names = CultureInfo.CurrentCulture.DateTimeFormat;
        return string.Join(", ", WeekOrder().Where(days.Contains).Select(names.GetAbbreviatedDayName));
    }

    public static string Minutes(int minutes) =>
        minutes % 60 == 0 && minutes >= 60
            ? (minutes == 60 ? "1 hour" : $"{minutes / 60} hours")
            : $"{minutes} minutes";

    public static string Offset(TimeSpan offset) =>
        $"UTC{(offset < TimeSpan.Zero ? "−" : "+")}{offset.Duration():hh\\:mm}";
}
