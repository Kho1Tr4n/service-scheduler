using Microsoft.Extensions.Logging;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;

namespace Scheduler.Application.Scheduling;

/// <summary>
/// Books an appointment. Rules run in the order of the error table in docs/system-design.md and the
/// first failure is returned. The exclusion constraints (ADR 0001) are the final check on every insert.
/// </summary>
public sealed partial class BookingService(
    ISchedulingReadStore store,
    IAppointmentWriter writer,
    TimeProvider clock,
    ILogger<BookingService> logger)
{
    public async Task<BookingResult> BookAsync(BookAppointmentCommand command, CancellationToken ct = default)
    {
        // 404
        var dealership = await store.GetDealershipAsync(command.DealershipId, ct);
        if (dealership is null) return new BookingResult.NotFound("dealership", command.DealershipId);
        var vehicle = await store.GetVehicleAsync(command.VehicleId, ct);
        if (vehicle is null) return new BookingResult.NotFound("vehicle", command.VehicleId);
        var serviceType = await store.GetServiceTypeAsync(command.ServiceTypeId, ct);
        if (serviceType is null) return new BookingResult.NotFound("serviceType", command.ServiceTypeId);

        // 422, in table order
        var calendar = DealershipCalendar.For(dealership);
        var start = command.StartAt.ToUniversalTime();
        var end = start.AddMinutes(serviceType.DurationMinutes);
        var now = clock.GetUtcNow();

        if (start <= now) return Reject(BookingErrorCodes.StartInPast);
        if (!calendar.IsOnGrid(start)) return Reject(BookingErrorCodes.OffGridStartTime);
        if (!calendar.IsWithinOpeningHours(start, end)) return Reject(BookingErrorCodes.OutsideOpeningHours);
        if (!await store.IsVehicleTypeSupportedAsync(serviceType.Id, vehicle.VehicleTypeId, ct))
            return Reject(BookingErrorCodes.VehicleTypeNotSupported);

        var technicians = await store.GetActiveTechniciansWithSkillAsync(dealership.Id, serviceType.RequiredSkillId, ct);
        if (technicians.Count == 0) return Reject(BookingErrorCodes.ServiceNotOffered);

        // Candidates: this dealership only. Appointments of the whole local day are loaded for the ranking.
        var bays = await store.GetActiveBaysAsync(dealership.Id, ct);
        var (dayStart, dayEnd) = calendar.DayRangeUtc(calendar.LocalDateOf(start));
        var appointments = await store.GetActiveAppointmentsAsync(
            bays.Select(b => b.Id).ToList(), technicians.Select(t => t.Technician.Id).ToList(),
            Min(dayStart, start), Max(dayEnd, end), ct);

        var candidates = CandidateRanker.Rank(new CandidateQuery(
            dealership.Id, serviceType.RequiredSkillId, start, end, bays, technicians, appointments, calendar));

        // Insert the best candidate; on 23P01 another request won that bay or technician, so try the next one.
        // The violated constraint says which resource is taken: later candidates using it are skipped, so a
        // taken technician cannot use up every attempt on other bays. Unknown constraint: just the next candidate.
        // Only SlotTakenException is retried: any other error propagates (500).
        var retries = 0;
        var takenBays = new HashSet<Guid>();
        var takenTechnicians = new HashSet<Guid>();
        foreach (var candidate in candidates)
        {
            if (retries >= MaxInsertAttempts) break;
            if (takenBays.Contains(candidate.BayId) || takenTechnicians.Contains(candidate.TechnicianId)) continue;

            var appointment = new Appointment
            {
                Id = Guid.CreateVersion7(now),
                VehicleId = vehicle.Id,
                ServiceTypeId = serviceType.Id,
                BayId = candidate.BayId,
                TechnicianId = candidate.TechnicianId,
                StartAt = start,
                EndAt = end,
                Price = serviceType.Price,
                Status = AppointmentStatus.Confirmed,
                CreatedAt = now,
            };
            try
            {
                await writer.InsertAsync(appointment, ct);
                return new BookingResult.Booked(appointment, dealership) { Retries = retries };
            }
            catch (SlotTakenException e)
            {
                retries++;
                if (e.ConstraintName == ExclusionConstraints.Technician) takenTechnicians.Add(candidate.TechnicianId);
                else if (e.ConstraintName == ExclusionConstraints.Bay) takenBays.Add(candidate.BayId);
                LogSlotTakenRetry(logger, dealership.Id, candidate.BayId, candidate.TechnicianId, start, e.ConstraintName, retries);
            }
        }

        return new BookingResult.Conflict([]) { Retries = retries };
    }

    /// <summary>Bounded retries on 23P01 (ADR 0001); after this many attempts the result is 409.</summary>
    public const int MaxInsertAttempts = 5;

    [LoggerMessage(EventId = 2001, EventName = "BookingSlotTakenRetry", Level = LogLevel.Warning,
        Message = "Insert rejected by {Constraint} (23P01) for bay {BayId} and technician {TechnicianId} at {StartAt} in dealership {DealershipId}; attempt {Attempt}, trying next candidate")]
    private static partial void LogSlotTakenRetry(ILogger logger, Guid dealershipId, Guid bayId, Guid technicianId,
        DateTimeOffset startAt, string? constraint, int attempt);

    private static BookingResult.Rejected Reject(string code) => new(code);
    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
