using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

public sealed record Candidate(Guid BayId, Guid TechnicianId);

public sealed record CandidateQuery(
    Guid DealershipId,
    Guid RequiredSkillId,
    DateTimeOffset Start,
    DateTimeOffset End,
    IReadOnlyList<Bay> Bays,
    IReadOnlyList<TechnicianWithSkills> Technicians,
    IReadOnlyList<Appointment> Appointments,
    DealershipCalendar Calendar);

/// <summary>
/// Orders (bay, technician) pairs to try for a booking. Pure: works only on what it is given.
/// Technicians: least booked minutes on the requested local day, ties by lowest id. Bays: lowest id first.
/// Under concurrency the ranking is best effort; the exclusion constraints decide (ADR 0001).
/// </summary>
public static class CandidateRanker
{
    public static IReadOnlyList<Candidate> Rank(CandidateQuery q)
    {
        var active = q.Appointments.Where(a => a.Status != AppointmentStatus.Cancelled).ToList();
        bool Overlaps(Appointment a) => a.StartAt < q.End && q.Start < a.EndAt; // half-open [start, end)

        var busyBays = active.Where(Overlaps).Select(a => a.BayId).ToHashSet();
        var busyTechnicians = active.Where(Overlaps).Select(a => a.TechnicianId).ToHashSet();

        var bays = q.Bays
            .Where(b => b.IsActive && b.DealershipId == q.DealershipId && !busyBays.Contains(b.Id))
            .OrderBy(b => b.Id)
            .ToList();

        var day = q.Calendar.LocalDateOf(q.Start);
        int BookedMinutes(Guid technicianId) => active
            .Where(a => a.TechnicianId == technicianId && q.Calendar.LocalDateOf(a.StartAt) == day)
            .Sum(a => (int)(a.EndAt - a.StartAt).TotalMinutes);

        var technicians = q.Technicians
            .Where(t => t.Technician.IsActive
                && t.Technician.DealershipId == q.DealershipId
                && t.SkillIds.Contains(q.RequiredSkillId)
                && !busyTechnicians.Contains(t.Technician.Id))
            .Select(t => t.Technician.Id)
            .OrderBy(BookedMinutes)
            .ThenBy(id => id)
            .ToList();

        return technicians.SelectMany(t => bays.Select(b => new Candidate(b.Id, t))).ToList();
    }
}
