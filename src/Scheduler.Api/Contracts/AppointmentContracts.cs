using System.Globalization;
using System.Text.RegularExpressions;
using Scheduler.Application.Scheduling;

namespace Scheduler.Api.Contracts;

/// <summary>Body of POST /appointments. Fields are nullable so a missing one is a 400, not a default value.</summary>
public sealed record BookAppointmentRequest(Guid? DealershipId, Guid? VehicleId, Guid? ServiceTypeId, string? StartAt)
{
    // ISO-8601 with an explicit offset: "Z" or "+hh:mm". A time without an offset is ambiguous and rejected.
    private static readonly Regex IsoWithOffset = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);

    /// <summary>The command, or the list of invalid fields.</summary>
    public (BookAppointmentCommand? Command, IReadOnlyList<string> Errors) ToCommand()
    {
        var errors = new List<string>();
        if (DealershipId is null) errors.Add("dealershipId is required.");
        if (VehicleId is null) errors.Add("vehicleId is required.");
        if (ServiceTypeId is null) errors.Add("serviceTypeId is required.");

        DateTimeOffset startAt = default;
        if (StartAt is null)
            errors.Add("startAt is required.");
        else if (!IsoWithOffset.IsMatch(StartAt)
            || !DateTimeOffset.TryParse(StartAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out startAt))
            errors.Add("startAt must be an ISO-8601 date-time with an offset, e.g. 2030-01-07T09:00:00Z.");

        return errors.Count > 0
            ? (null, errors)
            : (new BookAppointmentCommand(DealershipId!.Value, VehicleId!.Value, ServiceTypeId!.Value, startAt), errors);
    }
}

/// <summary>An appointment. Instants are UTC; local times use the dealership's offset at that instant.</summary>
public sealed record AppointmentResponse(
    Guid Id,
    Guid DealershipId,
    Guid VehicleId,
    Guid ServiceTypeId,
    Guid BayId,
    Guid TechnicianId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    DateTimeOffset LocalStartAt,
    DateTimeOffset LocalEndAt,
    decimal Price,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt)
{
    public static AppointmentResponse From(AppointmentView view)
    {
        var (a, dealership) = (view.Appointment, view.Dealership);
        var calendar = DealershipCalendar.For(dealership);
        return new AppointmentResponse(
            a.Id, dealership.Id, a.VehicleId, a.ServiceTypeId, a.BayId, a.TechnicianId,
            a.StartAt.ToUniversalTime(), a.EndAt.ToUniversalTime(), calendar.ToLocal(a.StartAt), calendar.ToLocal(a.EndAt),
            a.Price, a.Status.ToString(), a.CreatedAt.ToUniversalTime(), a.CancelledAt?.ToUniversalTime());
    }
}

/// <summary>
/// Free start times for one local day. Each start time is dealership-local with its UTC offset
/// (e.g. 2030-07-01T09:00:00+01:00), on the 15-minute grid, and the whole service fits in opening hours.
/// </summary>
public sealed record AvailabilityResponse(
    Guid DealershipId, Guid ServiceTypeId, DateOnly Date, string Timezone, IReadOnlyList<DateTimeOffset> StartTimes);
