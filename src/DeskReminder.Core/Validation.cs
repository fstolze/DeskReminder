namespace DeskReminder.Core;

/// <summary>What the editor submits when creating or changing a reminder.</summary>
public sealed record ReminderDraft(string Title, string? Note, Schedule Schedule);

public sealed class ReminderValidationException(IReadOnlyList<string> errors)
    : Exception("Reminder is invalid: " + string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>Thrown when an action would cancel an active (pending or snoozed) alert and the user has not confirmed it.</summary>
public sealed class ConfirmationRequiredException(Guid reminderId)
    : Exception("This reminder has an active alert. Confirm cancelling it before continuing.")
{
    public Guid ReminderId { get; } = reminderId;
}

public static class ReminderRules
{
    public const int TitleMaxLength = 200;
    public const int NoteMaxLength = 2000;
    public static readonly TimeSpan RelativeMin = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RelativeMax = TimeSpan.FromDays(365);

    /// <summary>A relative countdown (spec FR-02: 1 minute to 365 days), resolved to a UTC instant now.</summary>
    public static OneTimeSchedule FromRelative(DateTimeOffset nowUtc, TimeSpan duration)
    {
        if (duration < RelativeMin || duration > RelativeMax)
            throw new ReminderValidationException(["A countdown must be between 1 minute and 365 days."]);
        return new OneTimeSchedule((nowUtc + duration).ToUniversalTime());
    }

    public static IReadOnlyList<string> Validate(ReminderDraft draft, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var errors = new List<string>();

        var title = draft.Title?.Trim() ?? "";
        if (title.Length == 0) errors.Add("Title is required.");
        else if (title.Length > TitleMaxLength) errors.Add($"Title must be at most {TitleMaxLength} characters.");

        if (draft.Note is { Length: > NoteMaxLength }) errors.Add($"Note must be at most {NoteMaxLength} characters.");

        switch (draft.Schedule)
        {
            case OneTimeSchedule one when one.DueUtc <= nowUtc:
                errors.Add("The reminder time must be in the future.");
                break;
            case RecurringSchedule rec:
                if (!Enum.IsDefined(rec.Kind)) errors.Add("Unknown recurrence.");
                if (rec.Kind == RecurrenceKind.Weekly && rec.WeeklyDay is null)
                    errors.Add("Choose a day of the week for a weekly reminder.");
                else if (rec.WeeklyDay is { } d && !Enum.IsDefined(d))
                    errors.Add("Unknown day of the week.");
                if (rec.Kind == RecurrenceKind.SelectedDays && rec.Days is not { Count: > 0 })
                    errors.Add("Choose at least one day of the week.");
                else if (rec.Days is { } days && days.Any(day => !Enum.IsDefined(day)))
                    errors.Add("Unknown day of the week.");
                if (string.IsNullOrWhiteSpace(rec.TimeZoneId) || !TimeResolver.TryFindZone(rec.TimeZoneId, out _))
                    errors.Add("Unknown time zone.");
                break;
            case null:
                errors.Add("A schedule is required.");
                break;
        }
        return errors;
    }
}
