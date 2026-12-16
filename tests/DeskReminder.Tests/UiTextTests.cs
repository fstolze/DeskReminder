using DeskReminder.Core;
using DeskReminder.Infrastructure;
using DeskReminder.Ui;

namespace DeskReminder.Tests;

/// <summary>View logic of the WPF windows: list grouping and popup texts.</summary>
public class UiTextTests
{
    private static readonly TimeZoneInfo Zone = Zones.Eastern;
    // Wednesday 2026-12-16 10:00 Eastern (EST, UTC-5).
    private static readonly DateTimeOffset Now = Zones.EasternAt(2026, 12, 16, 10, 0, -5);

    private static Reminder Reminder(string title, Schedule schedule, bool enabled = true) => new()
    {
        Id = Guid.NewGuid(),
        Title = title,
        Enabled = enabled,
        Schedule = schedule,
        CreatedUtc = Now.AddDays(-1),
        UpdatedUtc = Now.AddDays(-1),
    };

    private static UpcomingItem Item(string title, DateTimeOffset? next, bool enabled = true, OccurrenceState? active = null) =>
        new(Reminder(title, new OneTimeSchedule(next ?? Now), enabled), next,
            active is { } state
                ? new Occurrence
                {
                    Key = title,
                    ReminderId = Guid.Empty,
                    DueUtc = Now,
                    LastScheduledUtc = Now,
                    State = state,
                    SnoozeUntilUtc = state == OccurrenceState.Snoozed ? Now.AddMinutes(15) : null,
                }
                : null);

    [Fact]
    public void List_groups_by_when_next_due_with_paused_and_active_apart()
    {
        UpcomingItem[] items =
        [
            Item("later", Now.AddDays(5)),
            Item("paused", Now.AddHours(1), enabled: false),
            Item("tonight", Now.AddHours(9)),
            Item("tomorrow", Now.AddDays(1)),
            Item("done", null),
            Item("showing", Now, active: OccurrenceState.Pending),
        ];

        var rows = ReminderListModel.Build(items, "", Now, Zone);

        Assert.Equal(["showing", "tonight", "tomorrow", "later", "done", "paused"], rows.Select(r => r.Title));
        Assert.Equal(["Showing now", "Today", "Tomorrow", "Later", "Done", "Paused"], rows.Select(r => r.GroupTitle));
    }

    [Fact]
    public void List_search_matches_title_and_note_ignoring_case()
    {
        var withNote = Item("Dentist", Now.AddHours(2)) with { };
        UpcomingItem[] items =
        [
            withNote with { Reminder = withNote.Reminder with { Note = "Bring the insurance CARD" } },
            Item("Gym class", Now.AddHours(3)),
        ];

        Assert.Equal(["Dentist"], ReminderListModel.Build(items, "card", Now, Zone).Select(r => r.Title));
        Assert.Equal(["Gym class"], ReminderListModel.Build(items, " GYM ", Now, Zone).Select(r => r.Title));
        Assert.Equal(2, ReminderListModel.Build(items, "", Now, Zone).Count);
    }

    [Fact]
    public void List_row_texts_for_snoozed_and_soon()
    {
        var snoozed = new ReminderRow(Item("s", Now.AddDays(1), active: OccurrenceState.Snoozed), ReminderGroup.Now, Now, Zone);
        Assert.Equal("snoozed", snoozed.Relative);
        Assert.True(snoozed.IsSoon);

        var soon = new ReminderRow(Item("a", Now.AddMinutes(45)), ReminderGroup.Today, Now, Zone);
        Assert.Equal("in 45 min", soon.Relative);
        Assert.True(soon.IsSoon);

        var notSoon = new ReminderRow(Item("b", Now.AddHours(3)), ReminderGroup.Today, Now, Zone);
        Assert.False(notSoon.IsSoon);
    }

    [Fact]
    public void Popup_status_says_due_then_overdue()
    {
        AlertItem Alert(int minutesLate, bool overdue) =>
            new("k", Guid.Empty, "t", null, Now.AddMinutes(-minutesLate), 0, overdue, false);

        Assert.StartsWith("Due now", AlertText.Status(Alert(0, false), Now, Zone), StringComparison.Ordinal);
        Assert.StartsWith("Due 3 min ago", AlertText.Status(Alert(3, false), Now, Zone), StringComparison.Ordinal);
        Assert.Equal("Overdue · 25 min ago", AlertText.Status(Alert(25, true), Now, Zone));
        Assert.Equal("Overdue · 1 day ago", AlertText.ShortStatus(Alert(26 * 60, true), Now));
        Assert.Equal("Overdue · 3 days ago", AlertText.ShortStatus(Alert(3 * 24 * 60 + 5, true), Now));
    }

    [Theory]
    [InlineData(new[] { 5, 10, 15, 30, 60 }, new[] { 5, 15, 60 })]
    [InlineData(new[] { 10, 20, 30 }, new[] { 10, 20, 30 })]
    [InlineData(new[] { 5, 120 }, new[] { 5, 120 })]
    public void Popup_snooze_chips_prefer_5_15_and_60(int[] presets, int[] chips) =>
        Assert.Equal(chips, AlertText.Chips(presets));

    [Theory]
    [InlineData(5, "5 min", "5 minutes")]
    [InlineData(60, "1 hour", "1 hour")]
    [InlineData(120, "2 hours", "2 hours")]
    [InlineData(90, "90 min", "90 minutes")]
    public void Popup_snooze_labels(int minutes, string chip, string menu)
    {
        Assert.Equal(chip, AlertText.ChipLabel(minutes));
        Assert.Equal(menu, AlertText.MenuLabel(minutes));
    }
}
