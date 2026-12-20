namespace Scheduler.Api.Endpoints;

/// <summary>
/// One structured line per POST /appointments (AC-26). Ids, times and outcome only: never customer
/// name, phone, email, VIN or plate. Add a field here only if it is an id or a non-personal value.
/// </summary>
public static partial class BookingLog
{
    public const int EventId = 2000;

    public sealed record Entry(
        string Outcome, string ErrorCode, int Retries,
        Guid? DealershipId = null, Guid? VehicleId = null, Guid? ServiceTypeId = null, DateTimeOffset? StartAt = null,
        Guid? AppointmentId = null, Guid? BayId = null, Guid? TechnicianId = null);

    public static void Write(ILogger logger, Entry e, long elapsedMs) =>
        BookingAttempt(logger, e.Outcome == "error" ? LogLevel.Error : LogLevel.Information,
            e.Outcome, e.ErrorCode, e.Retries, e.DealershipId, e.VehicleId, e.ServiceTypeId, e.StartAt,
            e.AppointmentId, e.BayId, e.TechnicianId, elapsedMs);

    [LoggerMessage(EventId = EventId, EventName = "BookingAttempt",
        Message = "Booking {Outcome} {ErrorCode} retries={Retries} dealership={DealershipId} vehicle={VehicleId} serviceType={ServiceTypeId} start={StartAt} appointment={AppointmentId} bay={BayId} technician={TechnicianId} in {ElapsedMs} ms")]
    private static partial void BookingAttempt(ILogger logger, LogLevel level,
        string outcome, string errorCode, int retries, Guid? dealershipId, Guid? vehicleId, Guid? serviceTypeId,
        DateTimeOffset? startAt, Guid? appointmentId, Guid? bayId, Guid? technicianId, long elapsedMs);
}
