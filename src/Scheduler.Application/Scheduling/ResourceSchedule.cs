using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

/// <summary>
/// The bookable resources of one dealership for one service type, with their non-cancelled appointments over a
/// time window. Used by booking and availability alike, so both pick free (bay, technician) pairs the same way:
/// through <see cref="CandidateRanker"/>, always within this dealership.
/// </summary>
public sealed class ResourceSchedule
{
    private readonly Dealership _dealership;
    private readonly ServiceType _serviceType;
    private readonly IReadOnlyList<Bay> _bays;
    private readonly IReadOnlyList<TechnicianWithSkills> _technicians;
    private readonly IReadOnlyList<Appointment> _appointments;

    private ResourceSchedule(Dealership dealership, ServiceType serviceType, DealershipCalendar calendar,
        IReadOnlyList<Bay> bays, IReadOnlyList<TechnicianWithSkills> technicians, IReadOnlyList<Appointment> appointments)
    {
        (_dealership, _serviceType, Calendar, _bays, _technicians, _appointments) =
            (dealership, serviceType, calendar, bays, technicians, appointments);
    }

    public DealershipCalendar Calendar { get; }

    /// <summary>Active skilled technicians of the dealership; empty means the service is not offered.</summary>
    public bool HasSkilledTechnicians => _technicians.Count > 0;

    /// <summary>
    /// Loads active bays, active technicians with the required skill, and appointments overlapping
    /// [<paramref name="from"/>, <paramref name="to"/>). The window must cover every local day whose
    /// booked minutes are ranked and every interval that will be asked about.
    /// </summary>
    public static async Task<ResourceSchedule> LoadAsync(ISchedulingReadStore store, Dealership dealership, ServiceType serviceType,
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var technicians = await store.GetActiveTechniciansWithSkillAsync(dealership.Id, serviceType.RequiredSkillId, ct);
        var bays = await store.GetActiveBaysAsync(dealership.Id, ct);
        var appointments = technicians.Count == 0
            ? []
            : await store.GetActiveAppointmentsAsync(bays.Select(b => b.Id).ToList(),
                technicians.Select(t => t.Technician.Id).ToList(), from, to, ct);
        return new ResourceSchedule(dealership, serviceType, DealershipCalendar.For(dealership), bays, technicians, appointments);
    }

    /// <summary>Free (bay, technician) pairs for [start, start + duration), best first.</summary>
    public IReadOnlyList<Candidate> CandidatesAt(DateTimeOffset start) =>
        CandidateRanker.Rank(new CandidateQuery(_dealership.Id, _serviceType.RequiredSkillId, start,
            start.AddMinutes(_serviceType.DurationMinutes), _bays, _technicians, _appointments, Calendar));
}
