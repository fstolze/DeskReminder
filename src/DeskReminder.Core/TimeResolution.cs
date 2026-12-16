namespace DeskReminder.Core;

/// <summary>Outcome of turning a local wall-clock time into a UTC instant for a one-time reminder.</summary>
public abstract record LocalTimeResolution
{
    private LocalTimeResolution() { }

    /// <summary>The local time maps to exactly one instant, or the caller chose one of two valid offsets.</summary>
    public sealed record Valid(DateTimeOffset Utc, TimeSpan Offset) : LocalTimeResolution;

    /// <summary>The local time falls in a DST gap and does not exist (spec §3: reject and request a valid time).</summary>
    public sealed record Invalid(DateTime Local) : LocalTimeResolution;

    /// <summary>The local time occurs twice (DST fall back); the user must pick an offset (spec §3).</summary>
    public sealed record Ambiguous(DateTime Local, IReadOnlyList<TimeSpan> Offsets) : LocalTimeResolution;
}

public static class TimeResolver
{
    /// <summary>
    /// Resolves a local date/time entered for a one-time reminder. Rejects non-existent times and requires
    /// an explicit offset for ambiguous ones.
    /// </summary>
    /// <param name="chosenOffset">For ambiguous times, the offset the user selected; ignored otherwise.</param>
    public static LocalTimeResolution ResolveOneTime(DateTime local, TimeZoneInfo zone, TimeSpan? chosenOffset = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(unspecified))
            return new LocalTimeResolution.Invalid(unspecified);

        if (zone.IsAmbiguousTime(unspecified))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(unspecified).OrderByDescending(o => o).ToArray();
            if (chosenOffset is { } chosen && offsets.Contains(chosen))
                return new LocalTimeResolution.Valid(ToUtc(unspecified, chosen), chosen);
            return new LocalTimeResolution.Ambiguous(unspecified, offsets);
        }

        var offset = zone.GetUtcOffset(unspecified);
        return new LocalTimeResolution.Valid(ToUtc(unspecified, offset), offset);
    }

    /// <summary>
    /// Resolves a recurring wall-clock time on a given local date (spec §3):
    /// a time inside a DST gap shifts to the first valid local time after the gap;
    /// an ambiguous time uses the earlier of the two instants.
    /// </summary>
    public static DateTimeOffset ResolveRecurring(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(local))
        {
            // Gap boundaries fall on whole minutes; step to the first valid minute after the requested time.
            var probe = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, DateTimeKind.Unspecified);
            do probe = probe.AddMinutes(1);
            while (zone.IsInvalidTime(probe));
            local = probe;
        }

        if (zone.IsAmbiguousTime(local))
        {
            // The larger offset (daylight time) gives the earlier UTC instant.
            var earliest = zone.GetAmbiguousTimeOffsets(local).Max();
            return ToUtc(local, earliest);
        }

        return ToUtc(local, zone.GetUtcOffset(local));
    }

    public static TimeZoneInfo FindZone(string timeZoneId) => TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    public static bool TryFindZone(string timeZoneId, out TimeZoneInfo? zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            return true;
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            zone = null;
            return false;
        }
    }

    private static DateTimeOffset ToUtc(DateTime local, TimeSpan offset) =>
        new DateTimeOffset(local, offset).ToUniversalTime();
}
