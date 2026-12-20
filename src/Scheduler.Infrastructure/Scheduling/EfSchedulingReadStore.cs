using Microsoft.EntityFrameworkCore;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;

namespace Scheduler.Infrastructure.Scheduling;

/// <summary>Read-only queries for scheduling. No tracking: nothing read here is saved.</summary>
public sealed class EfSchedulingReadStore(SchedulerDbContext db) : ISchedulingReadStore
{
    public Task<Dealership?> GetDealershipAsync(Guid id, CancellationToken ct) =>
        db.Dealerships.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken ct) =>
        db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<ServiceType?> GetServiceTypeAsync(Guid id, CancellationToken ct) =>
        db.ServiceTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<bool> IsVehicleTypeSupportedAsync(Guid serviceTypeId, Guid vehicleTypeId, CancellationToken ct) =>
        db.ServiceTypeVehicleTypes.AnyAsync(x => x.ServiceTypeId == serviceTypeId && x.VehicleTypeId == vehicleTypeId, ct);

    public async Task<IReadOnlyList<Bay>> GetActiveBaysAsync(Guid dealershipId, CancellationToken ct) =>
        await db.Bays.AsNoTracking().Where(b => b.DealershipId == dealershipId && b.IsActive).ToListAsync(ct);

    public async Task<IReadOnlyList<TechnicianWithSkills>> GetActiveTechniciansWithSkillAsync(Guid dealershipId, Guid skillId, CancellationToken ct)
    {
        var technicians = await db.Technicians.AsNoTracking()
            .Where(t => t.DealershipId == dealershipId && t.IsActive
                && db.TechnicianSkills.Any(s => s.TechnicianId == t.Id && s.SkillId == skillId))
            .ToListAsync(ct);

        var ids = technicians.Select(t => t.Id).ToList();
        var skills = await db.TechnicianSkills.AsNoTracking().Where(s => ids.Contains(s.TechnicianId)).ToListAsync(ct);

        return technicians
            .Select(t => new TechnicianWithSkills(t, skills.Where(s => s.TechnicianId == t.Id).Select(s => s.SkillId).ToHashSet()))
            .ToList();
    }

    public async Task<IReadOnlyList<Appointment>> GetActiveAppointmentsAsync(
        IReadOnlyCollection<Guid> bayIds, IReadOnlyCollection<Guid> technicianIds,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        await db.Appointments.AsNoTracking()
            .Where(a => a.Status != AppointmentStatus.Cancelled
                && a.StartAt < to && from < a.EndAt // half-open overlap
                && (bayIds.Contains(a.BayId) || technicianIds.Contains(a.TechnicianId)))
            .ToListAsync(ct);

    public Task<Dealership?> GetDealershipOfBayAsync(Guid bayId, CancellationToken ct) =>
        db.Dealerships.AsNoTracking().FirstOrDefaultAsync(d => db.Bays.Any(b => b.Id == bayId && b.DealershipId == d.Id), ct);

    public Task<Appointment?> GetAppointmentAsync(Guid id, CancellationToken ct) =>
        db.Appointments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
}
