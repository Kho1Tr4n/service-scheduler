namespace Scheduler.Application.Scheduling;

/// <summary>
/// The time rules of a booking, in error-table order. Shared by <see cref="BookingService"/> (which returns the
/// code) and <see cref="AvailabilityService"/> (which lists only starts with no violation), so they cannot drift.
/// </summary>
public static class BookingRules
{
    /// <summary>The first violated rule's code, or null if [start, end) is a bookable time.</summary>
    public static string? FirstTimeViolation(DealershipCalendar calendar, DateTimeOffset start, DateTimeOffset end, DateTimeOffset now)
    {
        if (start <= now) return BookingErrorCodes.StartInPast; // started: start_at <= now
        if (!calendar.IsOnGrid(start)) return BookingErrorCodes.OffGridStartTime;
        if (!calendar.IsWithinOpeningHours(start, end)) return BookingErrorCodes.OutsideOpeningHours;
        return null;
    }
}
