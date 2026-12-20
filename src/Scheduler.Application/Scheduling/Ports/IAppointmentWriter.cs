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
}
