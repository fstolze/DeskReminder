using DeskReminder.Core;
using static DeskReminder.Tests.Zones;

namespace DeskReminder.Tests;

// 2026 US DST: starts Sunday 8 March 02:00 (EST -5 -> EDT -4), ends Sunday 1 November 02:00 (EDT -4 -> EST -5).
public class RecurrenceTests
{
    private static RecurringSchedule Rule(RecurrenceKind kind, int hour, int minute, DayOfWeek? day = null) =>
        new(kind, new TimeOnly(hour, minute), EasternId, day);

    [Fact]
    public void Daily_returns_same_day_when_time_not_yet_passed()
    {
        var after = EasternAt(2026, 12, 15, 8, 0, -5);
        Assert.Equal(EasternAt(2026, 12, 15, 9, 30, -5), Recurrence.NextAfter(Rule(RecurrenceKind.Daily, 9, 30), after, Eastern));
    }

    [Fact]
    public void Daily_returns_next_day_when_time_passed_or_equal()
    {
        var at = EasternAt(2026, 12, 15, 9, 30, -5);
        Assert.Equal(EasternAt(2026, 12, 16, 9, 30, -5), Recurrence.NextAfter(Rule(RecurrenceKind.Daily, 9, 30), at, Eastern));
    }

    [Fact]
    public void Weekdays_skip_from_friday_to_monday()
    {
        var fridayEvening = EasternAt(2026, 12, 18, 17, 0, -5); // Friday
        Assert.Equal(EasternAt(2026, 12, 21, 12, 0, -5), Recurrence.NextAfter(Rule(RecurrenceKind.Weekdays, 12, 0), fridayEvening, Eastern));
    }

    [Fact]
    public void Weekly_returns_the_configured_day()
    {
        var tuesday = EasternAt(2026, 12, 15, 10, 0, -5);
        var rule = Rule(RecurrenceKind.Weekly, 16, 0, DayOfWeek.Friday);
        Assert.Equal(EasternAt(2026, 12, 18, 16, 0, -5), Recurrence.NextAfter(rule, tuesday, Eastern));
        Assert.Equal(EasternAt(2026, 12, 25, 16, 0, -5), Recurrence.NextAfter(rule, EasternAt(2026, 12, 18, 16, 0, -5), Eastern));
    }

    [Fact]
    public void Weekly_without_day_is_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            Recurrence.NextAfter(Rule(RecurrenceKind.Weekly, 9, 0), EasternAt(2026, 12, 15, 0, 0, -5), Eastern));
    }

    [Fact]
    public void Spring_forward_gap_shifts_to_first_valid_time_after_gap()
    {
        // 02:30 does not exist on 8 March 2026; first valid local time after the gap is 03:00 EDT.
        var before = EasternAt(2026, 3, 8, 0, 0, -5);
        var next = Recurrence.NextAfter(Rule(RecurrenceKind.Daily, 2, 30), before, Eastern);
        Assert.Equal(EasternAt(2026, 3, 8, 3, 0, -4), next);

        // The following day is ordinary 02:30 EDT.
        Assert.Equal(EasternAt(2026, 3, 9, 2, 30, -4), Recurrence.NextAfter(Rule(RecurrenceKind.Daily, 2, 30), next, Eastern));
    }

    [Fact]
    public void Fall_back_uses_earlier_instant_once_per_local_date()
    {
        // 01:30 happens twice on 1 November 2026; use the earlier (EDT) instant and do not fire again at 01:30 EST.
        var rule = Rule(RecurrenceKind.Daily, 1, 30);
        var first = Recurrence.NextAfter(rule, EasternAt(2026, 11, 1, 0, 0, -4), Eastern);
        Assert.Equal(EasternAt(2026, 11, 1, 1, 30, -4), first);

        var second = Recurrence.NextAfter(rule, first, Eastern);
        Assert.Equal(EasternAt(2026, 11, 2, 1, 30, -5), second);
    }

    [Fact]
    public void Wall_clock_time_is_kept_across_dst_change()
    {
        var rule = Rule(RecurrenceKind.Daily, 9, 0);
        var instants = Recurrence.Between(rule, EasternAt(2026, 3, 6, 12, 0, -5), EasternAt(2026, 3, 10, 12, 0, -4), Eastern).ToList();
        Assert.Equal(
            [EasternAt(2026, 3, 7, 9, 0, -5), EasternAt(2026, 3, 8, 9, 0, -4), EasternAt(2026, 3, 9, 9, 0, -4), EasternAt(2026, 3, 10, 9, 0, -4)],
            instants);
    }

    [Fact]
    public void Schedule_stays_anchored_to_its_zone_when_evaluated_from_another_zone()
    {
        // Evaluating with the stored zone gives the same instant regardless of the host zone (time-zone travel).
        var rule = Rule(RecurrenceKind.Daily, 9, 0);
        var after = EasternAt(2026, 12, 15, 0, 0, -5);
        var next = Recurrence.NextAfter(rule, after, Eastern);
        Assert.Equal(EasternAt(2026, 12, 15, 9, 0, -5), next);
        Assert.Equal(23, TimeZoneInfo.ConvertTime(next, Tokyo).Hour); // shown as 23:00 for a traveller in Tokyo
    }

    [Fact]
    public void Between_respects_limit_and_exclusive_start()
    {
        var rule = Rule(RecurrenceKind.Daily, 9, 0);
        var start = EasternAt(2026, 1, 1, 9, 0, -5);
        var all = Recurrence.Between(rule, start, start.AddDays(365), Eastern).ToList();
        Assert.Equal(365, all.Count);
        Assert.DoesNotContain(start, all);
        Assert.Equal(10, Recurrence.Between(rule, start, start.AddDays(365), Eastern, limit: 10).Count());
    }
}

public class TimeResolverTests
{
    [Fact]
    public void One_time_in_gap_is_invalid()
    {
        var result = TimeResolver.ResolveOneTime(new DateTime(2026, 3, 8, 2, 30, 0), Eastern);
        Assert.IsType<LocalTimeResolution.Invalid>(result);
    }

    [Fact]
    public void One_time_in_overlap_requires_offset_choice()
    {
        var local = new DateTime(2026, 11, 1, 1, 30, 0);
        var ambiguous = Assert.IsType<LocalTimeResolution.Ambiguous>(TimeResolver.ResolveOneTime(local, Eastern));
        Assert.Equal([TimeSpan.FromHours(-4), TimeSpan.FromHours(-5)], ambiguous.Offsets);

        var chosen = Assert.IsType<LocalTimeResolution.Valid>(TimeResolver.ResolveOneTime(local, Eastern, TimeSpan.FromHours(-5)));
        Assert.Equal(EasternAt(2026, 11, 1, 1, 30, -5), chosen.Utc);
    }

    [Fact]
    public void One_time_ambiguous_with_wrong_offset_stays_ambiguous()
    {
        var result = TimeResolver.ResolveOneTime(new DateTime(2026, 11, 1, 1, 30, 0), Eastern, TimeSpan.FromHours(-7));
        Assert.IsType<LocalTimeResolution.Ambiguous>(result);
    }

    [Fact]
    public void One_time_ordinary_time_resolves_to_utc()
    {
        var valid = Assert.IsType<LocalTimeResolution.Valid>(TimeResolver.ResolveOneTime(new DateTime(2026, 12, 15, 14, 0, 0), Eastern));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 19, 0, 0, TimeSpan.Zero), valid.Utc);
        Assert.Equal(TimeSpan.FromHours(-5), valid.Offset);
    }
}
