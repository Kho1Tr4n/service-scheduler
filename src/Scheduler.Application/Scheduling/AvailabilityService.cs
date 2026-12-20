using Scheduler.Application.Scheduling.Ports;

namespace Scheduler.Application.Scheduling;

/// <summary>
/// Free start times for one dealership-local day (AC-20, AC-21). Uses the same time rules
/// (<see cref="BookingRules"/>) and the same pair selection (<see cref="ResourceSchedule"/>) as booking:
/// a listed start is one that booking would accept at this moment.
/// </summary>
public sealed class AvailabilityService(ISchedulingReadStore store, TimeProvider clock)
{
    public async Task<AvailabilityResult> GetAsync(Guid dealershipId, Guid serviceTypeId, DateOnly localDate, CancellationToken ct = default)
    {
        var dealership = await store.GetDealershipAsync(dealershipId, ct);
        if (dealership is null) return new AvailabilityResult.NotFound("dealership", dealershipId);
        var serviceType = await store.GetServiceTypeAsync(serviceTypeId, ct);
        if (serviceType is null) return new AvailabilityResult.NotFound("serviceType", serviceTypeId);

        var calendar = DealershipCalendar.For(dealership);
        var (dayStart, dayEnd) = calendar.DayRangeUtc(localDate);
        var schedule = await ResourceSchedule.LoadAsync(store, dealership, serviceType, dayStart, dayEnd, ct);
        if (!schedule.HasSkilledTechnicians) return new AvailabilityResult.Slots(dealership, []);

        var now = clock.GetUtcNow();
        var free = calendar.GridStartsOn(localDate)
            .Where(start => BookingRules.FirstTimeViolation(calendar, start, start.AddMinutes(serviceType.DurationMinutes), now) is null)
            .Where(start => schedule.CandidatesAt(start).Count > 0)
            .ToList();
        return new AvailabilityResult.Slots(dealership, free);
    }
}
