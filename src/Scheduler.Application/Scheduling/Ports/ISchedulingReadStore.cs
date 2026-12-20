using Scheduler.Domain;

namespace Scheduler.Application.Scheduling.Ports;

/// <summary>A technician together with the ids of the skills they hold.</summary>
public sealed record TechnicianWithSkills(Technician Technician, IReadOnlySet<Guid> SkillIds);

/// <summary>Read side of scheduling. Implemented in Infrastructure.</summary>
public interface ISchedulingReadStore
{
    Task<Dealership?> GetDealershipAsync(Guid id, CancellationToken ct);
    Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken ct);
    Task<ServiceType?> GetServiceTypeAsync(Guid id, CancellationToken ct);
    Task<bool> IsVehicleTypeSupportedAsync(Guid serviceTypeId, Guid vehicleTypeId, CancellationToken ct);

    /// <summary>Active bays of this dealership only.</summary>
    Task<IReadOnlyList<Bay>> GetActiveBaysAsync(Guid dealershipId, CancellationToken ct);

    /// <summary>Active technicians of this dealership only that hold <paramref name="skillId"/>.</summary>
    Task<IReadOnlyList<TechnicianWithSkills>> GetActiveTechniciansWithSkillAsync(Guid dealershipId, Guid skillId, CancellationToken ct);

    /// <summary>Non-cancelled appointments on any of the given bays or technicians that overlap [from, to).</summary>
    Task<IReadOnlyList<Appointment>> GetActiveAppointmentsAsync(
        IReadOnlyCollection<Guid> bayIds, IReadOnlyCollection<Guid> technicianIds,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct);

    Task<Appointment?> GetAppointmentAsync(Guid id, CancellationToken ct);

    /// <summary>The dealership that owns the bay.</summary>
    Task<Dealership?> GetDealershipOfBayAsync(Guid bayId, CancellationToken ct);
}
