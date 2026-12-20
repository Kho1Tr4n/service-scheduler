using System.Globalization;
using Scheduler.Api.Contracts;
using Scheduler.Application.Scheduling;

namespace Scheduler.Api.Endpoints;

/// <summary>Maps HTTP to <see cref="AvailabilityService"/> and back. No scheduling logic here.</summary>
public static class AvailabilityEndpoints
{
    public static void MapAvailabilityEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet("/dealerships/{id}/availability", GetAsync)
            .Produces<AvailabilityResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

    // Query values are read as strings, so a missing or malformed one is an ordinary 400 ProblemDetails.
    private static async Task<IResult> GetAsync(string id, string? serviceTypeId, string? date,
        AvailabilityService availability, CancellationToken ct)
    {
        var errors = new List<string>();
        if (!Guid.TryParse(id, out var dealershipId)) errors.Add("id must be a GUID.");
        if (!Guid.TryParse(serviceTypeId, out var serviceType)) errors.Add("serviceTypeId is required and must be a GUID.");
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var localDate))
            errors.Add("date is required, as YYYY-MM-DD in the dealership's local time.");
        if (errors.Count > 0) return Problems.BadRequest(errors);

        return await availability.GetAsync(dealershipId, serviceType, localDate, ct) switch
        {
            AvailabilityResult.Slots s => Results.Ok(new AvailabilityResponse(
                s.Dealership.Id, serviceType, localDate, s.Dealership.Timezone, s.StartTimes)),
            AvailabilityResult.NotFound n => Problems.NotFound(n.Resource, n.Id),
            var other => throw new InvalidOperationException($"Unhandled availability result {other.GetType().Name}."),
        };
    }
}
