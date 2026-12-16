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
}

/// <summary>
/// Local wall-clock time anchored to <see cref="TimeZoneId"/> (the zone it was created in),
/// even if the host later moves to another zone (spec §3 "Recurring schedule").
/// </summary>
/// <param name="WeeklyDay">Required for <see cref="RecurrenceKind.Weekly"/>; ignored otherwise.</param>
public sealed record RecurringSchedule(RecurrenceKind Kind, TimeOnly TimeOfDay, string TimeZoneId, DayOfWeek? WeeklyDay = null) : Schedule;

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
}

/// <summary>The complete persisted state (state.json).</summary>
public sealed record StateDocument
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public AppSettings Settings { get; init; } = new();
    public IReadOnlyList<Reminder> Reminders { get; init; } = [];
    public IReadOnlyList<Occurrence> Occurrences { get; init; } = [];
}
