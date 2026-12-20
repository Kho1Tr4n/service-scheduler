using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

/// <summary>Reading and cancelling a single appointment.</summary>
public sealed class AppointmentService(ISchedulingReadStore store, IAppointmentWriter writer, TimeProvider clock)
{
    public async Task<AppointmentView?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var appointment = await store.GetAppointmentAsync(id, ct);
        if (appointment is null) return null;
        var dealership = await store.GetDealershipOfBayAsync(appointment.BayId, ct)
            ?? throw new InvalidOperationException($"Bay {appointment.BayId} of appointment {id} has no dealership.");
        return new AppointmentView(appointment, dealership);
    }

    /// <summary>
    /// Soft cancel. Order: unknown → 404; already cancelled → current state (200); started
    /// (start_at &lt;= now, the start instant belongs to [start, end)) → 422; otherwise cancel now.
    /// </summary>
    public async Task<CancelResult> CancelAsync(Guid id, CancellationToken ct = default)
    {
        var view = await GetAsync(id, ct);
        if (view is null) return new CancelResult.NotFound(id);

        var appointment = view.Appointment;
        if (appointment.Status == AppointmentStatus.Cancelled) return new CancelResult.Cancelled(view, WasAlreadyCancelled: true);

        var now = clock.GetUtcNow();
        if (appointment.StartAt <= now) return new CancelResult.Rejected(BookingErrorCodes.AppointmentInPast);

        if (!await writer.CancelAsync(id, now, ct))
        {
            // The writer refused. With this service that means a concurrent cancel won (we pass the same "now"
            // we checked above). The writer's start_at > now condition is defense in depth for other callers;
            // if it ever refuses, the appointment is still Confirmed and has started. Decide from what is stored.
            var current = await GetAsync(id, ct);
            if (current is null) return new CancelResult.NotFound(id);
            return current.Appointment.Status == AppointmentStatus.Cancelled
                ? new CancelResult.Cancelled(current, WasAlreadyCancelled: true)
                : new CancelResult.Rejected(BookingErrorCodes.AppointmentInPast);
        }

        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancelledAt = now;
        return new CancelResult.Cancelled(view);
    }
}
