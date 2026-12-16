using DeskReminder.Core;
using DeskReminder.Ui;

namespace DeskReminder.Tests;

public class EditorModelTests
{
    private static readonly TimeZoneInfo Zone = Zones.Eastern;
    // Wednesday 2026-12-16 10:10 Eastern (EST, UTC-5).
    private static readonly DateTimeOffset Now = Zones.EasternAt(2026, 12, 16, 10, 10, -5);

    [Theory]
    [InlineData("9:30", 9, 30)]
    [InlineData("9:30 PM", 21, 30)]
    [InlineData("9:30pm", 21, 30)]
    [InlineData("930", 9, 30)]
    [InlineData("1430", 14, 30)]
    [InlineData("21:15", 21, 15)]
    [InlineData("9pm", 21, 0)]
    [InlineData("9 AM", 9, 0)]
    [InlineData("9p", 21, 0)]
    [InlineData("7", 7, 0)]
    public void Typed_times_are_understood(string text, int hour, int minute)
    {
        Assert.True(TimeText.TryParse(text, out var time));
        Assert.Equal(new TimeOnly(hour, minute), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("25:00")]
    [InlineData("9:75")]
    public void Nonsense_times_are_rejected(string text) => Assert.False(TimeText.TryParse(text, out _));

    [Fact]
    public void New_reminder_suggests_the_next_half_hour_today()
    {
        var model = new EditorModel(null, Now, Zone);

        Assert.Equal(EditorKind.Once, model.Kind);
        Assert.True(TimeText.TryParse(model.Time, out var time));
        Assert.Equal(new TimeOnly(11, 0), time);
        Assert.Equal(new DateTime(2026, 12, 16), model.Date);
        Assert.Equal([DayOfWeek.Wednesday], model.Days);
        var schedule = Assert.IsType<OneTimeSchedule>(model.Build(Now).Schedule);
        Assert.Equal(Zones.EasternAt(2026, 12, 16, 11, 0, -5), schedule.DueUtc);
    }

    [Fact]
    public void Repeat_days_are_stored_in_their_simplest_form()
    {
        var model = new EditorModel(null, Now, Zone) { Kind = EditorKind.Repeat, Time = "8:00" };

        model.SetDays(Enum.GetValues<DayOfWeek>());
        Assert.Equal(RecurrenceKind.Daily, Assert.IsType<RecurringSchedule>(model.Build(Now).Schedule).Kind);

        model.SetDays(EditorModel.Weekdays);
        Assert.Equal(RecurrenceKind.Weekdays, Assert.IsType<RecurringSchedule>(model.Build(Now).Schedule).Kind);

        model.SetDays([DayOfWeek.Monday, DayOfWeek.Friday]);
        var selected = Assert.IsType<RecurringSchedule>(model.Build(Now).Schedule);
        Assert.Equal(RecurrenceKind.SelectedDays, selected.Kind);
        Assert.Equal(Zone.Id, selected.TimeZoneId);

        model.SetDays([]);
        Assert.Equal("Choose at least one day.", model.Build(Now).Problem);
    }

    [Fact]
    public void Existing_weekday_reminder_opens_as_repeat_with_its_days()
    {
        var existing = Reminder(new RecurringSchedule(RecurrenceKind.Weekdays, new TimeOnly(9, 15), Zones.EasternId));
        var model = new EditorModel(existing, Now, Zone);

        Assert.Equal(EditorKind.Repeat, model.Kind);
        Assert.Equal(EditorModel.Weekdays.ToHashSet(), model.Days);
        Assert.Equal(existing.Schedule, model.Build(Now).Schedule);
    }

    [Fact]
    public void Unchanged_one_time_keeps_its_exact_instant()
    {
        // A countdown sets seconds; re-saving after a title-only edit must not move it (or cancel its alert).
        var due = Now.AddMinutes(15).AddSeconds(37);
        var model = new EditorModel(Reminder(new OneTimeSchedule(due)), Now, Zone) { Title = "Renamed" };

        Assert.Equal(new OneTimeSchedule(due), model.Build(Now).Schedule);
    }

    [Fact]
    public void Countdown_adds_days_hours_and_minutes()
    {
        var model = new EditorModel(null, Now, Zone)
        {
            Kind = EditorKind.Countdown, CountdownDays = "1", CountdownHours = "2", CountdownMinutes = "",
        };
        Assert.Equal(new OneTimeSchedule(Now.AddDays(1).AddHours(2)), model.Build(Now).Schedule);

        model.CountdownDays = model.CountdownHours = model.CountdownMinutes = "";
        Assert.Equal("A countdown must be between 1 minute and 365 days.", model.Build(Now).Problem);

        model.CountdownMinutes = "ten";
        Assert.Equal("Enter whole numbers for days, hours and minutes.", model.Build(Now).Problem);
    }

    [Fact]
    public void Time_that_happens_twice_asks_which_one()
    {
        // 2026-11-01 01:30 happens twice in New York (clocks go back at 2:00 EDT).
        var model = new EditorModel(null, Now, Zone) { Date = new DateTime(2026, 11, 1), Time = "1:30" };

        var result = model.Build(Now);
        Assert.Null(result.Schedule);
        Assert.Equal(2, result.Ambiguous!.Count);

        model.ChosenOffset = result.Ambiguous[1].Offset;
        var schedule = Assert.IsType<OneTimeSchedule>(model.Build(Now).Schedule);
        Assert.Equal(Zones.EasternAt(2026, 11, 1, 1, 30, -5), schedule.DueUtc);
    }

    [Fact]
    public void Time_skipped_by_the_clocks_going_forward_is_rejected()
    {
        // 2027-03-14 02:30 doesn't exist in New York.
        var model = new EditorModel(null, Now, Zone) { Date = new DateTime(2027, 3, 14), Time = "2:30" };

        Assert.Contains("doesn't exist", model.Build(Now).Problem, StringComparison.Ordinal);
    }

    private static Reminder Reminder(Schedule schedule) => new()
    {
        Id = Guid.NewGuid(),
        Title = "Existing",
        Schedule = schedule,
        CreatedUtc = Now.AddDays(-1),
        UpdatedUtc = Now.AddDays(-1),
    };
}
