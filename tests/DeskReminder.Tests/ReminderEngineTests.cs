using DeskReminder.Core;
using static DeskReminder.Tests.Zones;

namespace DeskReminder.Tests;

public class ReminderEngineTests
{
    // Tuesday 15 December 2026, 10:00 EST.
    private static readonly DateTimeOffset Start = EasternAt(2026, 12, 15, 10, 0, -5);

    private static (ReminderEngine Engine, ManualClock Clock) NewEngine(StateDocument? state = null)
    {
        var clock = new ManualClock(Start, Eastern);
        return (new ReminderEngine(state ?? new StateDocument(), clock), clock);
    }

    // ---- One-time and relative ------------------------------------------------------------

    [Fact]
    public void One_time_fires_at_due_time_and_not_before()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.OneTime(Start.AddMinutes(30)));

        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.Empty(engine.Reconcile().NewlyPending);

        clock.Advance(TimeSpan.FromMinutes(1));
        var result = engine.Reconcile();
        Assert.True(result.Changed);
        var occ = Assert.Single(result.NewlyPending);
        Assert.Equal(r.Id, occ.ReminderId);
        Assert.Equal(Start.AddMinutes(30), occ.DueUtc);
        Assert.Equal(OccurrenceState.Pending, occ.State);
        Assert.Null(engine.NextOccurrenceUtc(engine.Get(r.Id)));
    }

    [Fact]
    public void Acknowledged_one_time_is_not_shown_again()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        Assert.True(engine.Acknowledge(occ.Key));
        Assert.False(engine.Acknowledge(occ.Key)); // second mirrored popup: no-op

        clock.Advance(TimeSpan.FromHours(1));
        var result = engine.Reconcile();
        Assert.Empty(result.NewlyPending);
        Assert.Empty(result.Pending);
    }

    [Fact]
    public void Relative_timer_is_resolved_to_an_absolute_instant()
    {
        var schedule = ReminderRules.FromRelative(Start, TimeSpan.FromMinutes(20));
        Assert.Equal(Start.AddMinutes(20), schedule.DueUtc);
        Assert.Throws<ReminderValidationException>(() => ReminderRules.FromRelative(Start, TimeSpan.FromSeconds(59)));
        Assert.Throws<ReminderValidationException>(() => ReminderRules.FromRelative(Start, TimeSpan.FromDays(366)));
    }

    [Fact]
    public void Overdue_one_time_is_shown_on_reconcile_with_original_due_time()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.OneTime(Start.AddMinutes(5)));
        clock.Advance(TimeSpan.FromHours(10)); // e.g. host asleep

        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        Assert.Equal(Start.AddMinutes(5), occ.DueUtc);
        Assert.True(ReminderEngine.IsOverdue(occ, clock.UtcNow));
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Pending_alert_becomes_overdue_only_after_five_minutes(int minutesLate, bool overdue)
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        clock.Advance(TimeSpan.FromMinutes(minutesLate));
        Assert.Equal(overdue, ReminderEngine.IsOverdue(occ, clock.UtcNow));
    }

    // ---- Recurrence and coalescing -------------------------------------------------------------

    [Fact]
    public void Recurring_does_not_fire_for_instances_before_creation()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Daily(9, 0)); // created at 10:00, so today's 09:00 is in the past
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Empty(engine.Reconcile().NewlyPending);
    }

    [Fact]
    public void Missed_recurring_instances_coalesce_into_one_alert()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.Daily(9, 0));

        clock.UtcNow = EasternAt(2026, 12, 18, 9, 30, -5); // 16th, 17th, 18th missed
        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        Assert.Equal(EasternAt(2026, 12, 18, 9, 0, -5), occ.LastScheduledUtc);
        Assert.Equal(2, occ.MissedCount);

        // Future occurrences follow the rule, not the acknowledgement time.
        clock.Advance(TimeSpan.FromHours(5));
        engine.Acknowledge(occ.Key);
        Assert.Equal(EasternAt(2026, 12, 19, 9, 0, -5), engine.NextOccurrenceUtc(engine.Get(r.Id)));
    }

    [Fact]
    public void Done_on_recurring_completes_only_current_occurrence()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.Weekdays(12, 0));
        clock.UtcNow = EasternAt(2026, 12, 15, 12, 0, -5);
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        engine.Acknowledge(occ.Key);
        Assert.True(engine.Get(r.Id).Enabled);
        Assert.Equal(EasternAt(2026, 12, 16, 12, 0, -5), engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.UtcNow = EasternAt(2026, 12, 16, 12, 0, -5);
        Assert.Single(engine.Reconcile().NewlyPending);
    }

    [Fact]
    public void Weekly_reminder_fires_on_its_day_only()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Weekly(DayOfWeek.Friday, 16, 0));
        clock.UtcNow = EasternAt(2026, 12, 17, 23, 0, -5); // Thursday night
        Assert.Empty(engine.Reconcile().NewlyPending);
        clock.UtcNow = EasternAt(2026, 12, 18, 16, 0, -5);
        Assert.Single(engine.Reconcile().NewlyPending);
    }

    // ---- Snooze --------------------------------------------------------------------------------

    [Fact]
    public void Snoozed_alert_returns_after_deadline()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        Assert.True(engine.Snooze(occ.Key, TimeSpan.FromMinutes(10)));
        clock.Advance(TimeSpan.FromMinutes(9));
        var before = engine.Reconcile();
        Assert.Empty(before.NewlyPending);
        Assert.Empty(before.Pending);

        clock.Advance(TimeSpan.FromMinutes(1));
        var back = Assert.Single(engine.Reconcile().NewlyPending);
        Assert.Equal(occ.Key, back.Key);
        Assert.Equal(OccurrenceState.Pending, back.State);
    }

    [Fact]
    public void Snooze_does_not_change_recurrence_and_new_instance_merges_without_resetting_snooze()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.Daily(9, 0));
        clock.UtcNow = EasternAt(2026, 12, 16, 9, 0, -5);
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        engine.Snooze(occ.Key, TimeSpan.FromDays(2)); // until 18th 09:00
        Assert.Equal(EasternAt(2026, 12, 17, 9, 0, -5), engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.UtcNow = EasternAt(2026, 12, 17, 9, 0, -5);
        var result = engine.Reconcile();
        Assert.Empty(result.NewlyPending);
        var merged = Assert.Single(engine.Occurrences);
        Assert.Equal(OccurrenceState.Snoozed, merged.State);
        Assert.Equal(EasternAt(2026, 12, 18, 9, 0, -5), merged.SnoozeUntilUtc);
        Assert.Equal(EasternAt(2026, 12, 17, 9, 0, -5), merged.LastScheduledUtc);
        Assert.Equal(1, merged.MissedCount);
    }

    [Fact]
    public void Snooze_duration_is_validated()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Snooze(occ.Key, TimeSpan.Zero));
        Assert.False(engine.Snooze("missing", TimeSpan.FromMinutes(5)));
    }

    // ---- Clock changes -------------------------------------------------------------------------

    [Fact]
    public void Backward_clock_change_does_not_replay_acknowledged_instances()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Daily(11, 0));
        engine.Add(Drafts.OneTime(Start.AddMinutes(30)));
        clock.UtcNow = EasternAt(2026, 12, 15, 11, 0, -5);
        foreach (var o in engine.Reconcile().NewlyPending) engine.Acknowledge(o.Key);

        clock.UtcNow = EasternAt(2026, 12, 15, 9, 0, -5); // clock moved back two hours
        Assert.Empty(engine.Reconcile().NewlyPending);
        clock.UtcNow = EasternAt(2026, 12, 15, 11, 30, -5); // and forward again past both instants
        Assert.Empty(engine.Reconcile().NewlyPending);
    }

    [Fact]
    public void Forward_clock_jump_coalesces_skipped_instances()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Daily(12, 0));
        clock.Advance(TimeSpan.FromDays(10));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        Assert.Equal(9, occ.MissedCount);
    }

    [Fact]
    public void Host_zone_change_does_not_move_recurring_instants()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.Daily(9, 0));
        var expected = EasternAt(2026, 12, 16, 9, 0, -5);
        Assert.Equal(expected, engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.Zone = Tokyo; // the host travels
        engine.OnTimeZoneDataChanged();
        Assert.Equal(expected, engine.NextOccurrenceUtc(engine.Get(r.Id)));
    }

    // ---- Edit, enable, delete ------------------------------------------------------------------

    [Fact]
    public void Schedule_edit_with_active_alert_requires_confirmation()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        var occ = Assert.Single(engine.Reconcile().NewlyPending);

        var newDraft = Drafts.OneTime(clock.UtcNow.AddHours(1));
        Assert.Throws<ConfirmationRequiredException>(() => engine.Update(r.Id, newDraft));
        Assert.Equal(OccurrenceState.Pending, engine.Occurrences.Single().State);

        engine.Update(r.Id, newDraft, confirmCancelActive: true);
        Assert.Equal(OccurrenceState.Cancelled, engine.Occurrences.Single(o => o.Key == occ.Key).State);
        Assert.Equal(clock.UtcNow.AddHours(1), engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Single(engine.Reconcile().NewlyPending);
    }

    [Fact]
    public void Title_only_edit_keeps_active_alert_without_confirmation()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        engine.Reconcile();

        var updated = engine.Update(r.Id, new ReminderDraft("Renamed", "note", r.Schedule));
        Assert.Equal("Renamed", updated.Title);
        Assert.Equal(OccurrenceState.Pending, engine.Occurrences.Single().State);
    }

    [Fact]
    public void Disabled_period_instances_are_not_replayed_on_enable()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.Daily(12, 0));
        engine.SetEnabled(r.Id, false);
        Assert.Null(engine.NextOccurrenceUtc(engine.Get(r.Id)));

        clock.Advance(TimeSpan.FromDays(3));
        Assert.Empty(engine.Reconcile().NewlyPending);

        engine.SetEnabled(r.Id, true);
        Assert.Empty(engine.Reconcile().NewlyPending);
        Assert.Equal(EasternAt(2026, 12, 18, 12, 0, -5), engine.NextOccurrenceUtc(engine.Get(r.Id)));
    }

    [Fact]
    public void Disable_and_delete_with_active_alert_require_confirmation()
    {
        var (engine, clock) = NewEngine();
        var r = engine.Add(Drafts.OneTime(Start.AddMinutes(1)));
        clock.Advance(TimeSpan.FromMinutes(1));
        engine.Reconcile();

        Assert.Throws<ConfirmationRequiredException>(() => engine.SetEnabled(r.Id, false));
        Assert.Throws<ConfirmationRequiredException>(() => engine.Delete(r.Id));

        engine.Delete(r.Id, confirmCancelActive: true);
        Assert.Empty(engine.Reminders);
        Assert.Empty(engine.Occurrences);
    }

    // ---- Validation ----------------------------------------------------------------------------

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Title_is_required(string title)
    {
        var (engine, _) = NewEngine();
        var ex = Assert.Throws<ReminderValidationException>(() => engine.Add(Drafts.OneTime(Start.AddHours(1), title)));
        Assert.Contains("Title is required.", ex.Errors);
    }

    [Fact]
    public void Field_lengths_are_validated()
    {
        var (engine, _) = NewEngine();
        Assert.Throws<ReminderValidationException>(() => engine.Add(Drafts.OneTime(Start.AddHours(1), new string('x', 201))));
        Assert.Throws<ReminderValidationException>(() =>
            engine.Add(new ReminderDraft("ok", new string('n', 2001), new OneTimeSchedule(Start.AddHours(1)))));
        engine.Add(new ReminderDraft(new string('x', 200), new string('n', 2000), new OneTimeSchedule(Start.AddHours(1))));
    }

    [Fact]
    public void Past_one_time_weekly_without_day_and_unknown_zone_are_rejected()
    {
        var (engine, _) = NewEngine();
        Assert.Throws<ReminderValidationException>(() => engine.Add(Drafts.OneTime(Start)));
        Assert.Throws<ReminderValidationException>(() => engine.Add(new ReminderDraft("w", null,
            new RecurringSchedule(RecurrenceKind.Weekly, new TimeOnly(9, 0), EasternId))));
        Assert.Throws<ReminderValidationException>(() => engine.Add(new ReminderDraft("z", null,
            new RecurringSchedule(RecurrenceKind.Daily, new TimeOnly(9, 0), "Not/AZone"))));
    }

    // ---- Queries and retention -----------------------------------------------------------------

    [Fact]
    public void Upcoming_is_sorted_by_next_time_with_inactive_last()
    {
        var (engine, _) = NewEngine();
        var later = engine.Add(Drafts.OneTime(Start.AddHours(5), "Later"));
        var sooner = engine.Add(Drafts.OneTime(Start.AddHours(1), "Sooner"));
        var off = engine.Add(Drafts.Daily(9, 0, "Off"));
        engine.SetEnabled(off.Id, false);
        var daily = engine.Add(Drafts.Daily(13, 0, "Daily"));

        Assert.Equal([sooner.Id, daily.Id, later.Id, off.Id], engine.Upcoming().Select(x => x.Reminder.Id));
    }

    [Fact]
    public void Next_wake_is_earliest_deadline()
    {
        var (engine, clock) = NewEngine();
        Assert.Null(engine.NextWakeUtc());
        engine.Add(Drafts.OneTime(Start.AddHours(3)));
        engine.Add(Drafts.Daily(11, 0));
        Assert.Equal(EasternAt(2026, 12, 15, 11, 0, -5), engine.NextWakeUtc());

        clock.Advance(TimeSpan.FromHours(2)); // 12:00, daily 11:00 not yet reconciled: wake is in the past
        Assert.True(engine.NextWakeUtc() <= clock.UtcNow);
    }

    [Fact]
    public void Resolved_history_is_purged_after_retention_without_replay()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Daily(11, 0));
        clock.UtcNow = EasternAt(2026, 12, 15, 11, 0, -5);
        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        engine.Acknowledge(occ.Key);

        clock.Advance(TimeSpan.FromDays(31)); // 31 missed days coalesce, old record is purged
        var result = engine.Reconcile();
        Assert.DoesNotContain(engine.Occurrences, o => o.Key == occ.Key);
        var current = Assert.Single(result.NewlyPending);
        Assert.Equal(30, current.MissedCount);
    }

    [Fact]
    public void Snapshot_round_trips_through_a_new_engine()
    {
        var (engine, clock) = NewEngine();
        engine.Add(Drafts.Daily(11, 0));
        clock.UtcNow = EasternAt(2026, 12, 15, 11, 0, -5);
        var occ = Assert.Single(engine.Reconcile().NewlyPending);
        engine.Snooze(occ.Key, TimeSpan.FromMinutes(15));

        var restarted = new ReminderEngine(engine.Snapshot(), clock);
        clock.Advance(TimeSpan.FromMinutes(15));
        var back = Assert.Single(restarted.Reconcile().NewlyPending);
        Assert.Equal(occ.Key, back.Key);
    }
}
