using System.Globalization;
using DeskReminder.Core;

namespace DeskReminder.Ui;

/// <summary>The sections of the reminder list, in display order.</summary>
internal enum ReminderGroup { Now, Today, Tomorrow, Later, Done, Paused }

/// <summary>Grouping and row texts for the reminder list; free of WPF so they can be unit tested.</summary>
internal static class ReminderListText
{
    public static ReminderGroup GroupOf(UpcomingItem item, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        if (!item.Reminder.Enabled) return ReminderGroup.Paused;
        if (item.ActiveOccurrence is not null) return ReminderGroup.Now;
        if (item.NextUtc is not { } next) return ReminderGroup.Done;
        var day = TimeZoneInfo.ConvertTime(next, zone).Date;
        var today = TimeZoneInfo.ConvertTime(nowUtc, zone).Date;
        return day <= today ? ReminderGroup.Today : day == today.AddDays(1) ? ReminderGroup.Tomorrow : ReminderGroup.Later;
    }

    public static string GroupTitle(ReminderGroup group) => group switch
    {
        ReminderGroup.Now => "Showing now",
        ReminderGroup.Today => "Today",
        ReminderGroup.Tomorrow => "Tomorrow",
        ReminderGroup.Later => "Later",
        ReminderGroup.Done => "Done",
        _ => "Paused",
    };

    /// <summary>The time on the right of a row: just the time for today and tomorrow, otherwise day and time.</summary>
    public static string NextText(UpcomingItem item, ReminderGroup group, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        if (item.ActiveOccurrence is { State: OccurrenceState.Snoozed, SnoozeUntilUtc: { } until })
            return TimeZoneInfo.ConvertTime(until, zone).ToString("t", CultureInfo.CurrentCulture);
        if (item.ActiveOccurrence is not null) return "Now";
        if (item.NextUtc is not { } next) return "";
        return group is ReminderGroup.Today or ReminderGroup.Tomorrow
            ? TimeZoneInfo.ConvertTime(next, zone).ToString("t", CultureInfo.CurrentCulture)
            : Formatting.When(next, zone, nowUtc);
    }

    /// <summary>The small text under the time: "in 48 min", "snoozed", "alert showing".</summary>
    public static string RelativeText(UpcomingItem item, DateTimeOffset nowUtc)
    {
        if (item.ActiveOccurrence is { State: OccurrenceState.Snoozed }) return "snoozed";
        if (item.ActiveOccurrence is not null) return "alert showing";
        if (!item.Reminder.Enabled || item.NextUtc is not { } next) return "";
        return Formatting.Relative(next, nowUtc);
    }

    /// <summary>Highlight times less than an hour away, and alerts that are showing or snoozed.</summary>
    public static bool IsSoon(UpcomingItem item, DateTimeOffset nowUtc) =>
        item.Reminder.Enabled && (item.ActiveOccurrence is not null ||
                                  item.NextUtc is { } next && next - nowUtc <= TimeSpan.FromHours(1));

    public static bool Matches(Reminder reminder, string search) =>
        string.IsNullOrWhiteSpace(search)
        || reminder.Title.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase)
        || (reminder.Note?.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase) ?? false);
}

/// <summary>One reminder in the list.</summary>
internal sealed class ReminderRow : Observable
{
    public ReminderRow(UpcomingItem item, ReminderGroup group, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        var r = item.Reminder;
        Id = r.Id;
        Title = r.Title;
        Enabled = r.Enabled;
        IsRepeating = r.Schedule is RecurringSchedule;
        Schedule = Formatting.Schedule(r.Schedule, zone);
        Next = ReminderListText.NextText(item, group, nowUtc, zone);
        Relative = ReminderListText.RelativeText(item, nowUtc);
        IsSoon = ReminderListText.IsSoon(item, nowUtc);
        Group = group;
        GroupTitle = ReminderListText.GroupTitle(group);
        AccessibleText = string.Join(", ", new[] { Title, Schedule, Next, Relative }.Where(s => s.Length > 0));
    }

    public Guid Id { get; }
    public ReminderGroup Group { get; }
    public string GroupTitle { get; }
    public string Title { get; }
    public bool Enabled { get; }
    public bool IsRepeating { get; }
    public string Schedule { get; }
    public string Next { get; }
    public string Relative { get; }
    public bool IsSoon { get; }
    public string AccessibleText { get; }
    public string ToggleText => Enabled ? "_Pause" : "_Resume";

    /// <summary>Segoe Fluent Icons glyph: pause, repeat or bell.</summary>
    public string Icon => !Enabled ? "" : IsRepeating ? "" : "";
}


/// <summary>State of the reminder list window.</summary>
internal sealed class ReminderListModel : Observable
{
    private string _search = "";
    private string _summary = "";
    private bool _isEmpty;
    private bool _noMatches;

    private IReadOnlyList<ReminderRow> _rows = [];

    /// <summary>
    /// All visible rows, sorted by group and time; the window groups them by <see cref="ReminderRow.GroupTitle"/>.
    /// Replaced as a whole on each update, so the view regroups once instead of once per row.
    /// </summary>
    public IReadOnlyList<ReminderRow> Rows { get => _rows; private set => Set(ref _rows, value); }

    public string Search { get => _search; set => Set(ref _search, value ?? ""); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public bool IsEmpty { get => _isEmpty; private set => Set(ref _isEmpty, value); }
    public bool NoMatches { get => _noMatches; private set => Set(ref _noMatches, value); }

    public void Update(IReadOnlyList<UpcomingItem> items, DateTimeOffset nowUtc, TimeZoneInfo zone)
    {
        Rows = Build(items, Search, nowUtc, zone);

        IsEmpty = items.Count == 0;
        NoMatches = !IsEmpty && Rows.Count == 0;
        var active = items.Count(u => u.ActiveOccurrence is not null);
        Summary = $"{items.Count} reminder{(items.Count == 1 ? "" : "s")}" +
                  (active > 0 ? $" · {active} alert{(active == 1 ? "" : "s")} open" : "");
    }

    /// <summary>Rows matching the search, in group order, then by next time and title.</summary>
    public static List<ReminderRow> Build(IReadOnlyList<UpcomingItem> items, string search, DateTimeOffset nowUtc, TimeZoneInfo zone) =>
        items
            .Where(i => ReminderListText.Matches(i.Reminder, search))
            .Select(i => (Item: i, Group: ReminderListText.GroupOf(i, nowUtc, zone)))
            .OrderBy(x => x.Group)
            .ThenBy(x => x.Item.ActiveOccurrence?.SnoozeUntilUtc ?? x.Item.NextUtc ?? DateTimeOffset.MaxValue)
            .ThenBy(x => x.Item.Reminder.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => new ReminderRow(x.Item, x.Group, nowUtc, zone))
            .ToList();
}
