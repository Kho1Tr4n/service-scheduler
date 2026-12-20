using Scheduler.Application.Scheduling.Ports;

namespace Scheduler.Application.Scheduling;

/// <summary>Reading (and, from T8, cancelling) a single appointment.</summary>
public sealed class AppointmentService(ISchedulingReadStore store)
{
    public async Task<AppointmentView?> GetAsync(Guid id, CancellationToken ct = default)
    {
        var appointment = await store.GetAppointmentAsync(id, ct);
        if (appointment is null) return null;
        var dealership = await store.GetDealershipOfBayAsync(appointment.BayId, ct)
            ?? throw new InvalidOperationException($"Bay {appointment.BayId} of appointment {id} has no dealership.");
        return new AppointmentView(appointment, dealership);
    }
}
