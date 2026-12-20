using Scheduler.Application.Scheduling;

namespace Scheduler.Api.Endpoints;

/// <summary>RFC 7807 responses. Business errors carry a machine-readable "code" (docs/system-design.md, Errors).</summary>
public static class Problems
{
    public static IResult BadRequest(IEnumerable<string> errors) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest, title: "Malformed request", detail: string.Join(" ", errors));

    public static IResult NotFound(string resource, Guid id) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: $"Unknown {resource} '{id}'.");

    public static IResult Unprocessable(string code) => Results.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity, title: Titles.GetValueOrDefault(code, code),
        extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult NoAvailability(IReadOnlyList<DateTimeOffset> alternatives) => Results.Problem(
        statusCode: StatusCodes.Status409Conflict, title: Titles[BookingErrorCodes.NoAvailability],
        extensions: new Dictionary<string, object?> { ["code"] = BookingErrorCodes.NoAvailability, ["alternatives"] = alternatives });

    private static readonly Dictionary<string, string> Titles = new()
    {
        [BookingErrorCodes.StartInPast] = "The start time is in the past.",
        [BookingErrorCodes.OffGridStartTime] = "The start time is not on the 15-minute grid.",
        [BookingErrorCodes.OutsideOpeningHours] = "The appointment is outside the dealership's opening hours.",
        [BookingErrorCodes.VehicleTypeNotSupported] = "The service type does not support this vehicle type.",
        [BookingErrorCodes.ServiceNotOffered] = "The dealership has no active technician for this service.",
        [BookingErrorCodes.NoAvailability] = "No bay and technician are free at this start time.",
        [BookingErrorCodes.AppointmentInPast] = "The appointment has already started.",
    };
}
