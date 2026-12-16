namespace DeskReminder.Core;

/// <summary>Structural validation of persisted state (spec §4: validate IDs, timestamps, enums and field lengths).</summary>
public static class StateValidator
{
    public static IReadOnlyList<string> Validate(StateDocument? state)
    {
        if (state is null) return ["State is empty."];
        var errors = new List<string>();

        if (state.SchemaVersion != StateDocument.CurrentSchemaVersion)
            errors.Add($"Unsupported schema version {state.SchemaVersion}.");

        if (state.Settings is null) errors.Add("Settings are missing.");
        else
        {
            if (!Enum.IsDefined(state.Settings.MonitorMode)) errors.Add("Unknown monitor mode.");
            if (!Enum.IsDefined(state.Settings.PopupPlacement)) errors.Add("Unknown popup placement.");
        if (!Enum.IsDefined(state.Settings.Theme)) errors.Add("Unknown theme.");
        if (!Enum.IsDefined(state.Settings.Accent)) errors.Add("Unknown accent color.");
            if (state.Settings.SnoozePresetsMinutes is null || state.Settings.SnoozePresetsMinutes.Count == 0 ||
                state.Settings.SnoozePresetsMinutes.Any(m => m is < 1 or > 1440))
                errors.Add("Snooze presets must be 1 to 1440 minutes.");
        }

        var reminderIds = new HashSet<Guid>();
        foreach (var r in state.Reminders ?? [])
        {
            if (r is null) { errors.Add("Null reminder."); continue; }
            var label = $"Reminder {r.Id}";
            if (r.Id == Guid.Empty) errors.Add($"{label}: empty ID.");
            if (!reminderIds.Add(r.Id)) errors.Add($"{label}: duplicate ID.");
            if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > ReminderRules.TitleMaxLength) errors.Add($"{label}: invalid title.");
            if (r.Note is { Length: > ReminderRules.NoteMaxLength }) errors.Add($"{label}: note too long.");
            switch (r.Schedule)
            {
                case null:
                    errors.Add($"{label}: missing schedule.");
                    break;
                case RecurringSchedule rec:
                    if (!Enum.IsDefined(rec.Kind)) errors.Add($"{label}: unknown recurrence.");
                    if (rec.Kind == RecurrenceKind.Weekly && rec.WeeklyDay is null) errors.Add($"{label}: weekly without a day.");
                    if (rec.WeeklyDay is { } d && !Enum.IsDefined(d)) errors.Add($"{label}: unknown weekday.");
                    if (rec.Kind == RecurrenceKind.SelectedDays && rec.Days is not { Count: > 0 }) errors.Add($"{label}: selected days without any day.");
                    if (rec.Days is { } days && days.Any(day => !Enum.IsDefined(day))) errors.Add($"{label}: unknown weekday in selected days.");
                    if (string.IsNullOrWhiteSpace(rec.TimeZoneId)) errors.Add($"{label}: missing time zone.");
                    break;
            }
            if (r.UpdatedUtc < r.CreatedUtc) errors.Add($"{label}: updated before created.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in state.Occurrences ?? [])
        {
            if (o is null) { errors.Add("Null occurrence."); continue; }
            var label = $"Occurrence {o.Key}";
            if (string.IsNullOrWhiteSpace(o.Key) || o.Key.Length > 100) errors.Add($"{label}: invalid key.");
            else if (!keys.Add(o.Key)) errors.Add($"{label}: duplicate key.");
            if (!reminderIds.Contains(o.ReminderId)) errors.Add($"{label}: unknown reminder.");
            if (!Enum.IsDefined(o.State)) errors.Add($"{label}: unknown state.");
            if (o.MissedCount < 0) errors.Add($"{label}: negative missed count.");
            if (o.LastScheduledUtc < o.DueUtc) errors.Add($"{label}: last scheduled before due.");
            if (o.State == OccurrenceState.Snoozed && o.SnoozeUntilUtc is null) errors.Add($"{label}: snoozed without a deadline.");
            if (o.State is OccurrenceState.Acknowledged or OccurrenceState.Cancelled && o.ResolvedUtc is null)
                errors.Add($"{label}: resolved without a time.");
        }

        return errors;
    }
}
