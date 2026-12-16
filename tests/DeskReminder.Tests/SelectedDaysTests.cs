using DeskReminder.Core;
using DeskReminder.Infrastructure;
using static DeskReminder.Tests.Zones;

namespace DeskReminder.Tests;

public sealed class SelectedDaysTests : IDisposable
{
    private static readonly TimeOnly Nine = new(9, 0);
    private static readonly RecurringSchedule MonWedFri =
        new(RecurrenceKind.SelectedDays, Nine, EasternId, Days: [DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Wednesday]);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DeskReminderTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Fires_only_on_the_selected_days()
    {
        // From Monday 14 Dec 2026, 09:00 EST onwards: Wed 16, Fri 18, Mon 21, Wed 23.
        var instants = Recurrence.Between(MonWedFri, EasternAt(2026, 12, 14, 9, 0, -5), EasternAt(2026, 12, 23, 9, 0, -5), Eastern).ToList();
        Assert.Equal(
            [EasternAt(2026, 12, 16, 9, 0, -5), EasternAt(2026, 12, 18, 9, 0, -5), EasternAt(2026, 12, 21, 9, 0, -5), EasternAt(2026, 12, 23, 9, 0, -5)],
            instants);
    }

    [Fact]
    public void Weekend_only_schedule_skips_the_week()
    {
        var weekend = RecurringSchedule.ForDays([DayOfWeek.Saturday, DayOfWeek.Sunday], Nine, EasternId);
        Assert.Equal(RecurrenceKind.SelectedDays, weekend.Kind);
        Assert.Equal(EasternAt(2026, 12, 19, 9, 0, -5), Recurrence.NextAfter(weekend, EasternAt(2026, 12, 14, 12, 0, -5), Eastern));
    }

    [Fact]
    public void Days_are_stored_sorted_without_duplicates()
    {
        var schedule = new RecurringSchedule(RecurrenceKind.SelectedDays, Nine, EasternId,
            Days: [DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Friday]);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], schedule.Days);
    }

    [Fact]
    public void For_days_uses_the_simplest_kind()
    {
        Assert.Equal(RecurrenceKind.Daily, RecurringSchedule.ForDays(Enum.GetValues<DayOfWeek>(), Nine, EasternId).Kind);

        var weekdays = RecurringSchedule.ForDays([DayOfWeek.Friday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday], Nine, EasternId);
        Assert.Equal(RecurrenceKind.Weekdays, weekdays.Kind);
        Assert.Null(weekdays.Days);

        var weekly = RecurringSchedule.ForDays([DayOfWeek.Thursday], Nine, EasternId);
        Assert.Equal(RecurrenceKind.Weekly, weekly.Kind);
        Assert.Equal(DayOfWeek.Thursday, weekly.WeeklyDay);

        Assert.Equal(MonWedFri, RecurringSchedule.ForDays([DayOfWeek.Wednesday, DayOfWeek.Monday, DayOfWeek.Friday], Nine, EasternId));
        Assert.Throws<ArgumentException>(() => RecurringSchedule.ForDays([], Nine, EasternId));
    }

    [Fact]
    public void Effective_days_cover_every_kind()
    {
        Assert.Equal(7, new RecurringSchedule(RecurrenceKind.Daily, Nine, EasternId).EffectiveDays().Count);
        Assert.Equal(5, new RecurringSchedule(RecurrenceKind.Weekdays, Nine, EasternId).EffectiveDays().Count);
        Assert.Equal([DayOfWeek.Sunday], new RecurringSchedule(RecurrenceKind.Weekly, Nine, EasternId, DayOfWeek.Sunday).EffectiveDays());
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday], MonWedFri.EffectiveDays());
    }

    [Fact]
    public void Equal_day_sets_are_equal_schedules()
    {
        var copy = new RecurringSchedule(RecurrenceKind.SelectedDays, Nine, EasternId, Days: [DayOfWeek.Wednesday, DayOfWeek.Friday, DayOfWeek.Monday]);
        Assert.Equal(MonWedFri, copy);
        Assert.True((Schedule)MonWedFri == copy);
        Assert.Equal(MonWedFri.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(MonWedFri, copy with { Days = [DayOfWeek.Monday] });
        Assert.NotEqual(MonWedFri, copy with { TimeOfDay = new TimeOnly(10, 0) });
    }

    [Fact]
    public void Empty_or_unknown_days_are_rejected()
    {
        var now = EasternAt(2026, 12, 15, 10, 0, -5);
        var empty = new ReminderDraft("x", null, new RecurringSchedule(RecurrenceKind.SelectedDays, Nine, EasternId, Days: []));
        Assert.Contains("Choose at least one day of the week.", ReminderRules.Validate(empty, now));
        var unknown = new ReminderDraft("x", null, new RecurringSchedule(RecurrenceKind.SelectedDays, Nine, EasternId, Days: [(DayOfWeek)9]));
        Assert.Contains("Unknown day of the week.", ReminderRules.Validate(unknown, now));
        Assert.Throws<ArgumentException>(() => Recurrence.NextAfter(empty.Schedule as RecurringSchedule ?? throw new InvalidOperationException(), now, Eastern));
    }

    [Fact]
    public void Engine_fires_on_selected_days_and_title_edit_keeps_alert()
    {
        var clock = new ManualClock(EasternAt(2026, 12, 14, 10, 0, -5), Eastern); // Monday, after 09:00
        var engine = new ReminderEngine(new StateDocument(), clock);
        var r = engine.Add(new ReminderDraft("Gym", null, MonWedFri));
        Assert.Equal(EasternAt(2026, 12, 16, 9, 0, -5), engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.UtcNow = EasternAt(2026, 12, 16, 9, 0, -5);
        Assert.Single(engine.Reconcile().NewlyPending);

        // Same days built in another order: not a schedule change, so no confirmation and the alert stays.
        var sameDays = RecurringSchedule.ForDays([DayOfWeek.Friday, DayOfWeek.Wednesday, DayOfWeek.Monday], Nine, EasternId);
        engine.Update(r.Id, new ReminderDraft("Gym class", null, sameDays));
        Assert.Equal(OccurrenceState.Pending, engine.Occurrences.Single().State);

        // A different set of days is a schedule change and needs confirmation while the alert is active.
        Assert.Throws<ConfirmationRequiredException>(() =>
            engine.Update(r.Id, new ReminderDraft("Gym class", null, RecurringSchedule.ForDays([DayOfWeek.Tuesday, DayOfWeek.Thursday], Nine, EasternId))));
    }

    [Fact]
    public void Selected_days_round_trip_through_the_state_file()
    {
        var clock = new ManualClock(EasternAt(2026, 12, 14, 10, 0, -5), Eastern);
        var engine = new ReminderEngine(new StateDocument(), clock);
        engine.Add(new ReminderDraft("Gym", null, MonWedFri));
        var repo = new JsonStateRepository(_dir, clock);
        repo.Load();
        repo.Save(engine.Snapshot());

        var json = File.ReadAllText(repo.StatePath);
        Assert.Contains("\"kind\": \"selectedDays\"", json, StringComparison.Ordinal);
        Assert.Contains("\"monday\"", json, StringComparison.Ordinal);

        var loaded = new JsonStateRepository(_dir, clock).Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(MonWedFri, loaded.Document.Reminders.Single().Schedule);
    }

    [Fact]
    public void Saved_selected_days_without_days_are_invalid()
    {
        var clock = new ManualClock(EasternAt(2026, 12, 14, 10, 0, -5), Eastern);
        var state = new StateDocument
        {
            Reminders =
            [
                new Reminder
                {
                    Id = Guid.NewGuid(), Title = "x", CreatedUtc = clock.UtcNow, UpdatedUtc = clock.UtcNow,
                    Schedule = new RecurringSchedule(RecurrenceKind.SelectedDays, Nine, EasternId, Days: []),
                },
            ],
        };
        Assert.Contains(StateValidator.Validate(state), e => e.Contains("selected days without any day", StringComparison.Ordinal));
    }
}
