using System.Text.Json.Serialization;

namespace DeskReminder.Core;

/// <summary>When a reminder fires. One-time schedules hold a UTC instant; recurring ones hold local wall-clock time in a fixed zone.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(OneTimeSchedule), "oneTime")]
[JsonDerivedType(typeof(RecurringSchedule), "recurring")]
public abstract record Schedule;

/// <summary>
/// An absolute instant (spec §3 "Absolute one-time" and "Relative timer"). Relative timers are resolved
/// to an instant when saved so a restart does not reset the countdown.
/// </summary>
public sealed record OneTimeSchedule(DateTimeOffset DueUtc) : Schedule;

public enum RecurrenceKind
{
    Daily,
    Weekdays,
    Weekly,
    /// <summary>Any set of days of the week, held in <see cref="RecurringSchedule.Days"/>.</summary>
    SelectedDays,
}

/// <summary>
/// Local wall-clock time anchored to <see cref="TimeZoneId"/> (the zone it was created in),
/// even if the host later moves to another zone (spec §3 "Recurring schedule").
/// </summary>
/// <param name="WeeklyDay">Required for <see cref="RecurrenceKind.Weekly"/>; ignored otherwise.</param>
/// <param name="Days">Required (at least one day) for <see cref="RecurrenceKind.SelectedDays"/>; ignored otherwise.</param>
public sealed record RecurringSchedule(
    RecurrenceKind Kind,
    TimeOnly TimeOfDay,
    string TimeZoneId,
    DayOfWeek? WeeklyDay = null,
    IReadOnlyList<DayOfWeek>? Days = null) : Schedule
{
    private static readonly DayOfWeek[] MondayToFriday =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>Stored sorted (Sunday first) and without duplicates.</summary>
    public IReadOnlyList<DayOfWeek>? Days { get; init; } = Days?.Distinct().Order().ToArray();

    /// <summary>
    /// A schedule for the given days, stored in its simplest form: all seven days become Daily, Monday to
    /// Friday becomes Weekdays, a single day becomes Weekly, anything else SelectedDays.
    /// </summary>
    public static RecurringSchedule ForDays(IEnumerable<DayOfWeek> days, TimeOnly timeOfDay, string timeZoneId)
    {
        ArgumentNullException.ThrowIfNull(days);
        var set = days.Distinct().Order().ToArray();
        if (set.Length == 0) throw new ArgumentException("Choose at least one day.", nameof(days));
        if (set.Length == 7) return new RecurringSchedule(RecurrenceKind.Daily, timeOfDay, timeZoneId);
        if (set.SequenceEqual(MondayToFriday)) return new RecurringSchedule(RecurrenceKind.Weekdays, timeOfDay, timeZoneId);
        if (set.Length == 1) return new RecurringSchedule(RecurrenceKind.Weekly, timeOfDay, timeZoneId, set[0]);
        return new RecurringSchedule(RecurrenceKind.SelectedDays, timeOfDay, timeZoneId, Days: set);
    }

    /// <summary>The days of the week this schedule fires on, whatever its kind.</summary>
    public IReadOnlyList<DayOfWeek> EffectiveDays() => Kind switch
    {
        RecurrenceKind.Daily => Enum.GetValues<DayOfWeek>(),
        RecurrenceKind.Weekdays => MondayToFriday,
        RecurrenceKind.Weekly => WeeklyDay is { } day ? [day] : [],
        RecurrenceKind.SelectedDays => Days ?? [],
        _ => [],
    };

    // Value equality including the day list (a record compares lists by reference), so an unchanged schedule
    // is recognised as unchanged when a reminder is edited or reloaded.
    public bool Equals(RecurringSchedule? other) =>
        other is not null &&
        Kind == other.Kind &&
        TimeOfDay == other.TimeOfDay &&
        string.Equals(TimeZoneId, other.TimeZoneId, StringComparison.Ordinal) &&
        WeeklyDay == other.WeeklyDay &&
        (Days ?? []).SequenceEqual(other.Days ?? []);

    public override int GetHashCode() =>
        HashCode.Combine(Kind, TimeOfDay, TimeZoneId, WeeklyDay, (Days ?? []).Aggregate(0, (mask, d) => mask | (1 << (int)d)));
}

public sealed record Reminder
{
    public required Guid Id { get; init; }
    public required string Title { get; init; }
    public string? Note { get; init; }
    public bool Enabled { get; init; } = true;
    public required Schedule Schedule { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public required DateTimeOffset UpdatedUtc { get; init; }

    /// <summary>
    /// Durable recurrence watermark: the latest scheduled instant that has already been turned into an
    /// occurrence or deliberately skipped. Instances at or before it are never materialized again, so
    /// acknowledged instances are not replayed when the clock moves backward or history is purged.
    /// For one-time reminders a non-null value means the reminder has fired.
    /// </summary>
    public DateTimeOffset? WatermarkUtc { get; init; }
}

public enum OccurrenceState
{
    Pending,
    Snoozed,
    Acknowledged,
    Cancelled,
}

/// <summary>
/// A materialized alert for one reminder (spec §3 state model: Pending ↔ Snoozed → Acknowledged).
/// The "Scheduled" state is implicit: future instances are computed, not stored.
/// </summary>
public sealed record Occurrence
{
    /// <summary>Deterministic identity: reminder ID + first scheduled UTC instant.</summary>
    public required string Key { get; init; }
    public required Guid ReminderId { get; init; }
    /// <summary>The scheduled instant this occurrence was created for.</summary>
    public required DateTimeOffset DueUtc { get; init; }
    /// <summary>The most recent scheduled instant merged into this occurrence (equals <see cref="DueUtc"/> unless instances were coalesced).</summary>
    public required DateTimeOffset LastScheduledUtc { get; init; }
    /// <summary>Number of additional scheduled instances coalesced into this alert.</summary>
    public int MissedCount { get; init; }
    public required OccurrenceState State { get; init; }
    public DateTimeOffset? SnoozeUntilUtc { get; init; }
    public DateTimeOffset? AcknowledgedUtc { get; init; }
    /// <summary>When the occurrence reached a terminal state (Acknowledged or Cancelled); drives history retention.</summary>
    public DateTimeOffset? ResolvedUtc { get; init; }

    [JsonIgnore]
    public bool IsActive => State is OccurrenceState.Pending or OccurrenceState.Snoozed;

    public static string MakeKey(Guid reminderId, DateTimeOffset scheduledUtc) =>
        $"{reminderId:N}@{scheduledUtc.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}";
}

public enum MonitorMode
{
    Active,
    Primary,
    All,
}

public enum PopupPlacement
{
    Center,
}

public sealed record AppSettings
{
    public bool StartupEnabled { get; init; }
    public MonitorMode MonitorMode { get; init; } = MonitorMode.Active;
    public IReadOnlyList<int> SnoozePresetsMinutes { get; init; } = [5, 10, 15, 30, 60];
    public PopupPlacement PopupPlacement { get; init; } = PopupPlacement.Center;
    public bool CompatibilityMode { get; init; }
    public bool SoundEnabled { get; init; }
    public bool DiagnosticsEnabled { get; init; }
    /// <summary>Light or dark windows; the popup keeps its own colours.</summary>
    public ThemePreference Theme { get; init; } = ThemePreference.System;
    /// <summary>Accent colour for buttons, selection and highlights.</summary>
    public AccentPreference Accent { get; init; } = AccentPreference.Windows;
}

/// <summary>Light or dark windows.</summary>
public enum ThemePreference { System, Light, Dark }

/// <summary>The accent colour: the one chosen in Windows, or DeskReminder's amber.</summary>
public enum AccentPreference { Windows, Amber }

/// <summary>The complete persisted state (state.json).</summary>
public sealed record StateDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public AppSettings Settings { get; init; } = new();
    public IReadOnlyList<Reminder> Reminders { get; init; } = [];
    public IReadOnlyList<Occurrence> Occurrences { get; init; } = [];
}
