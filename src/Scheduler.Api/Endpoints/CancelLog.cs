namespace Scheduler.Api.Endpoints;

/// <summary>
/// One structured line per POST /appointments/{id}/cancel (AC-28): appointment id, outcome, error code and
/// duration only. No customer data.
/// </summary>
public static partial class CancelLog
{
    public const int EventId = 2002;

    public static void Write(ILogger logger, Guid? appointmentId, string outcome, string errorCode, long elapsedMs) =>
        CancelAttempt(logger, outcome == "error" ? LogLevel.Error : LogLevel.Information, appointmentId, outcome, errorCode, elapsedMs);

    [LoggerMessage(EventId = EventId, EventName = "CancelAttempt",
        Message = "Cancel {Outcome} {ErrorCode} appointment={AppointmentId} in {ElapsedMs} ms")]
    private static partial void CancelAttempt(ILogger logger, LogLevel level, Guid? appointmentId, string outcome, string errorCode, long elapsedMs);
}
