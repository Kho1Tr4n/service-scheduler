using Scheduler.Domain;

namespace Scheduler.Application.Scheduling.Ports;

/// <summary>Write side of scheduling. Implemented in Infrastructure.</summary>
public interface IAppointmentWriter
{
    /// <summary>
    /// Inserts the appointment. Throws <see cref="SlotTakenException"/> when the database rejects it with
    /// an exclusion violation (SQLSTATE 23P01, ADR 0001). Any other failure propagates unchanged.
    /// The writer must be usable again after a <see cref="SlotTakenException"/>.
    /// </summary>
    Task InsertAsync(Appointment appointment, CancellationToken ct);

    /// <summary>
    /// Sets a Confirmed appointment to Cancelled at <paramref name="cancelledAt"/>. Returns false if nothing changed:
    /// it was not Confirmed any more (a concurrent cancel won), or, as defense in depth, it has started
    /// (start_at &lt;= <paramref name="cancelledAt"/>) even though the caller is expected to have checked that.
    /// Cancelling only frees the slot, so it needs no locks (ADR 0002).
    /// </summary>
    Task<bool> CancelAsync(Guid appointmentId, DateTimeOffset cancelledAt, CancellationToken ct);
}
