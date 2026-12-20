using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

public sealed record BookAppointmentCommand(Guid DealershipId, Guid VehicleId, Guid ServiceTypeId, DateTimeOffset StartAt);

/// <summary>Outcome of a booking. The API maps each case to an HTTP status.</summary>
public abstract record BookingResult
{
    /// <summary>Number of inserts rejected with 23P01 before the final outcome.</summary>
    public int Retries { get; init; }

    /// <summary>Booked; <paramref name="Dealership"/> is the one the bay and technician belong to (for local times).</summary>
    public sealed record Booked(Appointment Appointment, Dealership Dealership) : BookingResult;

    /// <summary>Unknown id; <paramref name="Resource"/> is e.g. "dealership".</summary>
    public sealed record NotFound(string Resource, Guid Id) : BookingResult;

    /// <summary>A business rule failed (422); <paramref name="Code"/> is one of <see cref="BookingErrorCodes"/>.</summary>
    public sealed record Rejected(string Code) : BookingResult;

    /// <summary>No free bay and technician pair (409 no_availability).</summary>
    public sealed record Conflict(IReadOnlyList<DateTimeOffset> Alternatives) : BookingResult;
}

/// <summary>An appointment with the dealership it belongs to (derived from its bay), for local-time display.</summary>
public sealed record AppointmentView(Appointment Appointment, Dealership Dealership);

/// <summary>Outcome of a cancel. The API maps each case to an HTTP status.</summary>
public abstract record CancelResult
{
    /// <summary>Cancelled now, or already cancelled before: the current state either way (200).</summary>
    /// <param name="WasAlreadyCancelled">True when it was cancelled before this request (incl. a concurrent cancel).</param>
    public sealed record Cancelled(AppointmentView View, bool WasAlreadyCancelled = false) : CancelResult;

    public sealed record NotFound(Guid Id) : CancelResult;

    /// <summary>A rule failed (422), e.g. <see cref="BookingErrorCodes.AppointmentInPast"/>.</summary>
    public sealed record Rejected(string Code) : CancelResult;
}

/// <summary>Outcome of an availability query. The API maps each case to an HTTP status.</summary>
public abstract record AvailabilityResult
{
    /// <summary>Free start times of the local day, as dealership-local DateTimeOffsets, earliest first.</summary>
    public sealed record Slots(Dealership Dealership, IReadOnlyList<DateTimeOffset> StartTimes) : AvailabilityResult;

    /// <summary>Unknown id; <paramref name="Resource"/> is "dealership" or "serviceType".</summary>
    public sealed record NotFound(string Resource, Guid Id) : AvailabilityResult;
}
