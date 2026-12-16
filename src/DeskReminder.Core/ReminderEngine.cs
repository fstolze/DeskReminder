namespace DeskReminder.Core;

/// <param name="Changed">True when state changed and must be persisted before any alert is shown.</param>
/// <param name="NewlyPending">Occurrences that became pending in this pass (new, coalesced into a new alert, or snooze expired).</param>
/// <param name="Pending">All pending occurrences, in due-time order.</param>
public sealed record ReconcileResult(bool Changed, IReadOnlyList<Occurrence> NewlyPending, IReadOnlyList<Occurrence> Pending);

/// <param name="NextUtc">Next future instance, or null when disabled or a fired one-time reminder.</param>
/// <param name="ActiveOccurrence">The reminder's pending or snoozed alert, if any.</param>
public sealed record UpcomingItem(Reminder Reminder, DateTimeOffset? NextUtc, Occurrence? ActiveOccurrence);

/// <summary>
/// Reminder model operations and scheduler policy (spec §3). Not thread-safe: the host must call it from a
/// single serialized loop and persist <see cref="Snapshot"/> after every change, before showing alerts.
/// </summary>
public sealed class ReminderEngine
{
    public static readonly TimeSpan HistoryRetention = TimeSpan.FromDays(30);
    /// <summary>A pending alert is shown as overdue once it has gone unanswered for longer than this.</summary>
    public static readonly TimeSpan OverdueThreshold = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan SnoozeMin = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan SnoozeMax = TimeSpan.FromDays(365);

    private readonly TimeProvider _clock;
    private readonly List<Reminder> _reminders;
    private readonly List<Occurrence> _occurrences;
    private readonly Dictionary<string, TimeZoneInfo?> _zones = new(StringComparer.Ordinal);

    public ReminderEngine(StateDocument state, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(clock);
        _clock = clock;
        Settings = state.Settings;
        _reminders = [.. state.Reminders];
        _occurrences = [.. state.Occurrences];
    }

    public AppSettings Settings { get; set; }
    public IReadOnlyList<Reminder> Reminders => _reminders;
    public IReadOnlyList<Occurrence> Occurrences => _occurrences;

    private DateTimeOffset Now => _clock.GetUtcNow().ToUniversalTime();

    public StateDocument Snapshot() => new()
    {
        Settings = Settings,
        Reminders = [.. _reminders],
        Occurrences = [.. _occurrences],
    };

    public Reminder Get(Guid id) =>
        _reminders.FirstOrDefault(r => r.Id == id) ?? throw new KeyNotFoundException($"Reminder {id} not found.");

    public bool HasActiveOccurrence(Guid reminderId) => _occurrences.Any(o => o.ReminderId == reminderId && o.IsActive);

    public Occurrence? ActiveOccurrenceFor(Guid reminderId) =>
        _occurrences.FirstOrDefault(o => o.ReminderId == reminderId && o.IsActive);

    // ---- Definition changes -------------------------------------------------------------------

    public Reminder Add(ReminderDraft draft)
    {
        var now = Now;
        ThrowIfInvalid(draft, now);
        var schedule = Normalize(draft.Schedule);
        var reminder = new Reminder
        {
            Id = Guid.NewGuid(),
            Title = draft.Title.Trim(),
            Note = NormalizeNote(draft.Note),
            Schedule = schedule,
            CreatedUtc = now,
            UpdatedUtc = now,
            WatermarkUtc = schedule is RecurringSchedule ? now : null,
        };
        _reminders.Add(reminder);
        return reminder;
    }

    /// <summary>
    /// Changes a reminder. A schedule change affects future occurrences only and, if an alert is active,
    /// requires <paramref name="confirmCancelActive"/> to cancel it first.
    /// </summary>
    public Reminder Update(Guid id, ReminderDraft draft, bool confirmCancelActive = false)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var now = Now;
        var existing = Get(id);
        var schedule = Normalize(draft.Schedule);
        var scheduleChanged = schedule != existing.Schedule;

        if (scheduleChanged) ThrowIfInvalid(draft, now);
        else ThrowIfInvalid(draft with { Schedule = new OneTimeSchedule(DateTimeOffset.MaxValue) }, now); // text-only edit

        if (scheduleChanged && HasActiveOccurrence(id))
        {
            if (!confirmCancelActive) throw new ConfirmationRequiredException(id);
            CancelActive(id, now);
        }

        var updated = existing with
        {
            Title = draft.Title.Trim(),
            Note = NormalizeNote(draft.Note),
            Schedule = schedule,
            UpdatedUtc = now,
            WatermarkUtc = !scheduleChanged ? existing.WatermarkUtc : schedule is RecurringSchedule ? now : null,
        };
        Replace(updated);
        return updated;
    }

    public void SetEnabled(Guid id, bool enabled, bool confirmCancelActive = false)
    {
        var now = Now;
        var existing = Get(id);
        if (existing.Enabled == enabled) return;

        if (!enabled)
        {
            if (HasActiveOccurrence(id))
            {
                if (!confirmCancelActive) throw new ConfirmationRequiredException(id);
                CancelActive(id, now);
            }
            Replace(existing with { Enabled = false, UpdatedUtc = now });
            return;
        }

        // Re-enabling does not replay instances that fell in the disabled period.
        var watermark = existing.Schedule is RecurringSchedule
            ? Max(existing.WatermarkUtc ?? existing.CreatedUtc, now)
            : existing.WatermarkUtc;
        Replace(existing with { Enabled = true, UpdatedUtc = now, WatermarkUtc = watermark });
    }

    public void Delete(Guid id, bool confirmCancelActive = false)
    {
        _ = Get(id);
        if (HasActiveOccurrence(id) && !confirmCancelActive) throw new ConfirmationRequiredException(id);
        _reminders.RemoveAll(r => r.Id == id);
        _occurrences.RemoveAll(o => o.ReminderId == id);
    }

    // ---- Alerts -------------------------------------------------------------------------------

    /// <summary>Snoozes an active alert. The reminder's recurrence is unchanged.</summary>
    public bool Snooze(string key, TimeSpan duration)
    {
        if (duration < SnoozeMin || duration > SnoozeMax)
            throw new ArgumentOutOfRangeException(nameof(duration), "Snooze must be between 1 minute and 365 days.");
        var index = _occurrences.FindIndex(o => o.Key == key);
        if (index < 0 || !_occurrences[index].IsActive) return false;
        _occurrences[index] = _occurrences[index] with { State = OccurrenceState.Snoozed, SnoozeUntilUtc = Now + duration };
        return true;
    }

    /// <summary>Completes the current occurrence only. Idempotent, so mirrored popups can all call it.</summary>
    public bool Acknowledge(string key)
    {
        var index = _occurrences.FindIndex(o => o.Key == key);
        if (index < 0 || !_occurrences[index].IsActive) return false;
        var now = Now;
        _occurrences[index] = _occurrences[index] with
        {
            State = OccurrenceState.Acknowledged,
            SnoozeUntilUtc = null,
            AcknowledgedUtc = now,
            ResolvedUtc = now,
        };
        return true;
    }

    /// <summary>
    /// Brings state up to date with the clock: expires snoozes, materializes due instances (coalescing missed
    /// recurring instances per reminder), and purges old history. Call on a timer and on startup, resume,
    /// unlock and clock or time-zone changes.
    /// </summary>
    public ReconcileResult Reconcile()
    {
        var now = Now;
        var changed = false;
        var newlyPending = new List<Occurrence>();

        for (var i = 0; i < _occurrences.Count; i++)
        {
            var o = _occurrences[i];
            if (o.State == OccurrenceState.Snoozed && o.SnoozeUntilUtc <= now)
            {
                _occurrences[i] = o with { State = OccurrenceState.Pending, SnoozeUntilUtc = null };
                newlyPending.Add(_occurrences[i]);
                changed = true;
            }
        }

        for (var i = 0; i < _reminders.Count; i++)
        {
            var reminder = _reminders[i];
            if (!reminder.Enabled) continue;

            switch (reminder.Schedule)
            {
                case OneTimeSchedule one when reminder.WatermarkUtc is null && one.DueUtc <= now:
                    newlyPending.Add(AddOccurrence(reminder.Id, one.DueUtc, one.DueUtc, missed: 0));
                    _reminders[i] = reminder with { WatermarkUtc = one.DueUtc };
                    changed = true;
                    break;

                case RecurringSchedule rec when Zone(rec.TimeZoneId) is { } zone:
                    var after = reminder.WatermarkUtc ?? reminder.CreatedUtc;
                    var due = Recurrence.Between(rec, after, now, zone).ToList();
                    if (due.Count == 0) break;
                    var latest = due[^1];
                    var activeIndex = _occurrences.FindIndex(o => o.ReminderId == reminder.Id && o.IsActive);
                    if (activeIndex >= 0)
                    {
                        // Merge into the existing alert without resetting its snooze.
                        var active = _occurrences[activeIndex];
                        _occurrences[activeIndex] = active with
                        {
                            LastScheduledUtc = latest,
                            MissedCount = active.MissedCount + due.Count,
                        };
                    }
                    else
                    {
                        newlyPending.Add(AddOccurrence(reminder.Id, latest, latest, missed: due.Count - 1));
                    }
                    _reminders[i] = reminder with { WatermarkUtc = latest };
                    changed = true;
                    break;
            }
        }

        var cutoff = now - HistoryRetention;
        if (_occurrences.RemoveAll(o => !o.IsActive && o.ResolvedUtc < cutoff) > 0) changed = true;

        var pending = _occurrences
            .Where(o => o.State == OccurrenceState.Pending)
            .OrderBy(o => o.LastScheduledUtc)
            .ToList();
        return new ReconcileResult(changed, newlyPending, pending);
    }

    // ---- Queries ------------------------------------------------------------------------------

    /// <summary>The next future instance for display, or null when disabled or a fired one-time reminder.</summary>
    public DateTimeOffset? NextOccurrenceUtc(Reminder reminder)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        if (!reminder.Enabled) return null;
        return reminder.Schedule switch
        {
            OneTimeSchedule one => reminder.WatermarkUtc is null ? one.DueUtc : null,
            RecurringSchedule rec when Zone(rec.TimeZoneId) is { } zone =>
                Recurrence.NextAfter(rec, Max(reminder.WatermarkUtc ?? reminder.CreatedUtc, Now), zone),
            _ => null,
        };
    }

    /// <summary>Reminders in ascending next-time order; those without a next time last (spec FR-03).</summary>
    public IReadOnlyList<UpcomingItem> Upcoming() =>
        _reminders
            .Select(r => new UpcomingItem(r, NextOccurrenceUtc(r), ActiveOccurrenceFor(r.Id)))
            .OrderBy(x => x.NextUtc is null)
            .ThenBy(x => x.NextUtc)
            .ThenBy(x => x.Reminder.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// The earliest deadline the host must wake for (a due instance or a snooze end). May be in the past,
    /// meaning reconcile now. Null when nothing is scheduled.
    /// </summary>
    public DateTimeOffset? NextWakeUtc()
    {
        DateTimeOffset? earliest = null;
        foreach (var o in _occurrences)
        {
            if (o.State == OccurrenceState.Snoozed && o.SnoozeUntilUtc is { } until) earliest = Min(earliest, until);
        }
        foreach (var r in _reminders.Where(r => r.Enabled))
        {
            DateTimeOffset? next = r.Schedule switch
            {
                OneTimeSchedule one when r.WatermarkUtc is null => one.DueUtc,
                RecurringSchedule rec when Zone(rec.TimeZoneId) is { } zone =>
                    Recurrence.NextAfter(rec, r.WatermarkUtc ?? r.CreatedUtc, zone),
                _ => null,
            };
            if (next is { } n) earliest = Min(earliest, n);
        }
        return earliest;
    }

    public static bool IsOverdue(Occurrence occurrence, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return occurrence.State == OccurrenceState.Pending && nowUtc - occurrence.LastScheduledUtc > OverdueThreshold;
    }

    /// <summary>Call after a system time-zone change so zone rules are reloaded on the next query.</summary>
    public void OnTimeZoneDataChanged()
    {
        TimeZoneInfo.ClearCachedData();
        _zones.Clear();
    }

    /// <summary>Recurring reminders whose stored time-zone ID is not known on this host; they are skipped.</summary>
    public IReadOnlyList<Reminder> RemindersWithUnknownZone() =>
        _reminders.Where(r => r.Schedule is RecurringSchedule rec && Zone(rec.TimeZoneId) is null).ToList();

    // ---- Helpers ------------------------------------------------------------------------------

    private Occurrence AddOccurrence(Guid reminderId, DateTimeOffset due, DateTimeOffset lastScheduled, int missed)
    {
        var key = Occurrence.MakeKey(reminderId, due);
        if (_occurrences.Any(o => o.Key == key))
        {
            var n = 2;
            while (_occurrences.Any(o => o.Key == $"{key}#{n}")) n++;
            key = $"{key}#{n}";
        }
        var occurrence = new Occurrence
        {
            Key = key,
            ReminderId = reminderId,
            DueUtc = due,
            LastScheduledUtc = lastScheduled,
            MissedCount = missed,
            State = OccurrenceState.Pending,
        };
        _occurrences.Add(occurrence);
        return occurrence;
    }

    private void CancelActive(Guid reminderId, DateTimeOffset now)
    {
        for (var i = 0; i < _occurrences.Count; i++)
        {
            if (_occurrences[i].ReminderId == reminderId && _occurrences[i].IsActive)
            {
                _occurrences[i] = _occurrences[i] with { State = OccurrenceState.Cancelled, SnoozeUntilUtc = null, ResolvedUtc = now };
            }
        }
    }

    private void Replace(Reminder updated)
    {
        var index = _reminders.FindIndex(r => r.Id == updated.Id);
        _reminders[index] = updated;
    }

    private TimeZoneInfo? Zone(string id)
    {
        if (!_zones.TryGetValue(id, out var zone))
        {
            TimeResolver.TryFindZone(id, out zone);
            _zones[id] = zone;
        }
        return zone;
    }

    private static void ThrowIfInvalid(ReminderDraft draft, DateTimeOffset now)
    {
        var errors = ReminderRules.Validate(draft, now);
        if (errors.Count > 0) throw new ReminderValidationException(errors);
    }

    private static Schedule Normalize(Schedule schedule) => schedule switch
    {
        OneTimeSchedule one => new OneTimeSchedule(one.DueUtc.ToUniversalTime()),
        _ => schedule,
    };

    private static string? NormalizeNote(string? note) => string.IsNullOrWhiteSpace(note) ? null : note;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private static DateTimeOffset Min(DateTimeOffset? a, DateTimeOffset b) => a is { } x && x < b ? x : b;
}
