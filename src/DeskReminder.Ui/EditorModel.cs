using System.Globalization;
using DeskReminder.Core;

namespace DeskReminder.Ui;

/// <summary>The three ways to schedule a reminder in the editor.</summary>
internal enum EditorKind { Once, Countdown, Repeat }

/// <summary>Reads times typed in many common forms: "9:30", "9:30 PM", "930", "21:30", "9pm", "9p", "9".</summary>
internal static partial class TimeText
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<h>\d{1,2})(?:[:.](?<m>\d{2})|(?<m2>\d{2}))?\s*(?<ap>[AP]\.?M?\.?)?$")]
    private static partial System.Text.RegularExpressions.Regex Pattern();

    public static bool TryParse(string? text, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().ToUpperInvariant();
        // The user's own AM/PM words (e.g. "a.m." or a translated designator) count as AM/PM.
        var culture = CultureInfo.CurrentCulture.DateTimeFormat;
        if (culture.AMDesignator.Length > 0) s = s.Replace(culture.AMDesignator.ToUpperInvariant(), "AM", StringComparison.Ordinal);
        if (culture.PMDesignator.Length > 0) s = s.Replace(culture.PMDesignator.ToUpperInvariant(), "PM", StringComparison.Ordinal);

        var m = Pattern().Match(s);
        if (!m.Success) return false;
        var hour = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minuteText = m.Groups["m"].Success ? m.Groups["m"].Value : m.Groups["m2"].Value;
        var minute = minuteText.Length > 0 ? int.Parse(minuteText, CultureInfo.InvariantCulture) : 0;
        if (minute > 59) return false;
        if (m.Groups["ap"].Success)
        {
            if (hour is < 1 or > 12) return false;
            var pm = m.Groups["ap"].Value.StartsWith('P');
            hour = hour % 12 + (pm ? 12 : 0);
        }
        else if (hour > 23)
        {
            return false;
        }
        time = new TimeOnly(hour, minute);
        return true;
    }
    public static string Format(TimeOnly time) => DateTime.Today.Add(time.ToTimeSpan()).ToString("t", CultureInfo.CurrentCulture);
}

/// <summary>A choice for a time that happens twice on a DST change.</summary>
internal sealed record OffsetChoice(TimeSpan Offset, bool First)
{
    public override string ToString() =>
        $"{(First ? "The first one" : "The second one")} ({(First ? "daylight time" : "standard time")}, {Formatting.Offset(Offset)})";
}

/// <summary>What the editor's inputs currently describe.</summary>
internal sealed record EditorResult(Schedule? Schedule, string? Problem, IReadOnlyList<OffsetChoice>? Ambiguous);

/// <summary>
/// The editor's inputs and the rules that turn them into a schedule (spec FR-01, FR-02); free of WPF so it can be
/// unit tested. Rejects times that don't exist on a DST change and asks which one is meant when a time occurs twice.
/// </summary>
internal sealed class EditorModel
{
    private readonly Schedule? _original;
    private readonly string _recurringZoneId;
    private (DateTime Date, string Time) _originalOnce;

    public EditorModel(Reminder? existing, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        Zone = zone;
        _original = existing?.Schedule;
        _recurringZoneId = existing?.Schedule is RecurringSchedule rec ? rec.TimeZoneId : zone.Id;

        // A new reminder suggests the next half hour, a 15-minute countdown and today's weekday.
        var now = TimeZoneInfo.ConvertTime(nowUtc, zone).DateTime;
        var suggested = now.Date.AddHours(now.Hour + 1).AddMinutes(now.Minute < 30 ? 0 : 30);
        Date = suggested.Date;
        Time = TimeText.Format(TimeOnly.FromDateTime(suggested));
        CountdownMinutes = "15";
        Days = [now.DayOfWeek];

        switch (existing?.Schedule)
        {
            case OneTimeSchedule one:
                var local = TimeZoneInfo.ConvertTime(one.DueUtc, zone).DateTime;
                Kind = EditorKind.Once;
                Date = local.Date;
                Time = TimeText.Format(TimeOnly.FromDateTime(local));
                break;
            case RecurringSchedule r:
                Kind = EditorKind.Repeat;
                Days = [.. r.EffectiveDays()];
                Time = TimeText.Format(r.TimeOfDay);
                break;
        }
        _originalOnce = (Date, Time);
        Title = existing?.Title ?? "";
        Note = existing?.Note?.ReplaceLineEndings() ?? "";
    }

    public TimeZoneInfo Zone { get; }
    public string Title { get; set; }
    public string Note { get; set; }
    public EditorKind Kind { get; set; }
    public DateTime Date { get; set; }
    public string Time { get; set; }
    public HashSet<DayOfWeek> Days { get; }
    public string CountdownDays { get; set; } = "";
    public string CountdownHours { get; set; } = "";
    public string CountdownMinutes { get; set; }
    /// <summary>The user's answer when the chosen time happens twice.</summary>
    public TimeSpan? ChosenOffset { get; set; }

    public static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
    public static readonly DayOfWeek[] Weekend = [DayOfWeek.Saturday, DayOfWeek.Sunday];

    public void SetDays(IEnumerable<DayOfWeek> days)
    {
        Days.Clear();
        Days.UnionWith(days);
    }

    /// <summary>Builds the schedule from the inputs, or a reason the user can fix.</summary>
    public EditorResult Build(DateTimeOffset nowUtc)
    {
        switch (Kind)
        {
            case EditorKind.Once:
            {
                if (!TimeText.TryParse(Time, out var time)) return Problem("Enter a time, for example 9:30 or 2:15 PM.");
                // An unchanged date and time keeps the original instant (a countdown may have set seconds).
                if (_original is OneTimeSchedule && (Date, Time) == _originalOnce) return new(_original, null, null);
                var local = Date.Date.Add(time.ToTimeSpan());
                switch (TimeResolver.ResolveOneTime(local, Zone, ChosenOffset))
                {
                    case LocalTimeResolution.Valid valid:
                        return new(new OneTimeSchedule(valid.Utc), null, null);
                    case LocalTimeResolution.Ambiguous ambiguous:
                        return new(null, "This time happens twice on this date because the clocks go back. Choose which one you mean.",
                            ambiguous.Offsets.Select((o, i) => new OffsetChoice(o, i == 0)).ToList());
                    default:
                        return Problem("That time doesn't exist on this date because the clocks go forward. Choose a different time.");
                }
            }
            case EditorKind.Countdown:
            {
                if (!Number(CountdownDays, out var d) || !Number(CountdownHours, out var h) || !Number(CountdownMinutes, out var m))
                    return Problem("Enter whole numbers for days, hours and minutes.");
                var duration = TimeSpan.FromDays(d) + TimeSpan.FromHours(h) + TimeSpan.FromMinutes(m);
                if (duration < ReminderRules.RelativeMin || duration > ReminderRules.RelativeMax)
                    return Problem("A countdown must be between 1 minute and 365 days.");
                return new(ReminderRules.FromRelative(nowUtc, duration), null, null);
            }
            default:
            {
                if (Days.Count == 0) return Problem("Choose at least one day.");
                if (!TimeText.TryParse(Time, out var time)) return Problem("Enter a time, for example 9:30 or 2:15 PM.");
                // Stored in its simplest form: every day as daily, Monday to Friday as weekdays, one day as weekly.
                return new(RecurringSchedule.ForDays(Days, time, _recurringZoneId), null, null);
            }
        }
    }

    /// <summary>The "Next:" line under the inputs.</summary>
    public string Preview(EditorResult result, DateTimeOffset nowUtc)
    {
        DateTimeOffset? next = result.Schedule switch
        {
            OneTimeSchedule one => one.DueUtc,
            RecurringSchedule rec when TimeResolver.TryFindZone(rec.TimeZoneId, out var z) => Recurrence.NextAfter(rec, nowUtc, z!),
            _ => null,
        };
        if (next is not { } n) return result.Problem ?? "";
        return n <= nowUtc ? "That time has already passed." : $"Next: {Formatting.When(n, Zone, nowUtc)} ({Formatting.Relative(n, nowUtc)})";
    }

    public static bool IsPast(EditorResult result, DateTimeOffset nowUtc) => result.Schedule is OneTimeSchedule one && one.DueUtc <= nowUtc;

    public ReminderDraft Draft(Schedule schedule) => new(Title, string.IsNullOrWhiteSpace(Note) ? null : Note, schedule);

    private static EditorResult Problem(string text) => new(null, text, null);

    private static bool Number(string text, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(text) || int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.CurrentCulture, out value);
    }
}
