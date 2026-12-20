using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Scheduler.Api.Contracts;
using Scheduler.Application.Scheduling;

namespace Scheduler.Api.Endpoints;

/// <summary>Maps HTTP to the application services and results back to HTTP. No booking logic here.</summary>
public static class AppointmentEndpoints
{
    public static void MapAppointmentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/appointments", BookAsync)
            .Accepts<BookAppointmentRequest>("application/json")
            .Produces<AppointmentResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        app.MapGet("/appointments/{id}", GetAsync)
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        app.MapPost("/appointments/{id}/cancel", CancelAsync)
            .Produces<AppointmentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
    }

    /// <summary>Writes exactly one CancelAttempt log line per request, whatever the outcome (AC-28).</summary>
    private static async Task<IResult> CancelAsync(string id, AppointmentService appointments, TimeProvider clock,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger("Scheduler.Api.Cancel");
        var started = clock.GetTimestamp();
        long Elapsed() => (long)clock.GetElapsedTime(started).TotalMilliseconds;

        if (!Guid.TryParse(id, out var appointmentId))
        {
            CancelLog.Write(logger, null, "rejected", "invalid_request", Elapsed());
            return Problems.BadRequest(["id must be a GUID."]);
        }

        CancelResult result;
        try
        {
            result = await appointments.CancelAsync(appointmentId, ct);
        }
        catch (Exception)
        {
            CancelLog.Write(logger, appointmentId, "error", "internal_error", Elapsed());
            throw; // the exception handler turns it into a 500 ProblemDetails
        }

        var (response, outcome, code) = result switch
        {
            CancelResult.Cancelled c => (Results.Ok(AppointmentResponse.From(c.View)),
                c.WasAlreadyCancelled ? "already_cancelled" : "cancelled", ""),
            CancelResult.NotFound n => (Problems.NotFound("appointment", n.Id), "rejected", "not_found"),
            CancelResult.Rejected r => (Problems.Unprocessable(r.Code), "rejected", r.Code),
            var other => throw new InvalidOperationException($"Unhandled cancel result {other.GetType().Name}."),
        };
        CancelLog.Write(logger, appointmentId, outcome, code, Elapsed());
        return response;
    }

    /// <summary>Writes exactly one BookingAttempt log line per request, whatever the outcome (AC-26).</summary>
    private static async Task<IResult> BookAsync(HttpRequest http, BookingService booking, IOptions<JsonOptions> json,
        TimeProvider clock, ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger("Scheduler.Api.Booking");
        var started = clock.GetTimestamp();
        var parsed = new StrongBox<BookAppointmentCommand?>(); // set once the body is valid, so an error line still has the ids
        try
        {
            var (result, entry) = await HandleBookAsync(http, booking, json, parsed, ct);
            BookingLog.Write(logger, entry, (long)clock.GetElapsedTime(started).TotalMilliseconds);
            return result;
        }
        catch (Exception)
        {
            var c = parsed.Value;
            BookingLog.Write(logger, new BookingLog.Entry("error", "internal_error", 0,
                c?.DealershipId, c?.VehicleId, c?.ServiceTypeId, c?.StartAt.ToUniversalTime()),
                (long)clock.GetElapsedTime(started).TotalMilliseconds);
            throw; // the exception handler turns it into a 500 ProblemDetails
        }
    }

    // The body is read here, not by model binding, so a malformed body is an ordinary 400 result.
    private static async Task<(IResult, BookingLog.Entry)> HandleBookAsync(
        HttpRequest http, BookingService booking, IOptions<JsonOptions> json, StrongBox<BookAppointmentCommand?> parsed, CancellationToken ct)
    {
        static (IResult, BookingLog.Entry) Invalid(params string[] errors) =>
            (Problems.BadRequest(errors), new BookingLog.Entry("rejected", "invalid_request", 0));

        BookAppointmentRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<BookAppointmentRequest>(http.Body, json.Value.SerializerOptions, ct);
        }
        catch (JsonException)
        {
            return Invalid("The body is not valid JSON or has a field of the wrong type.");
        }

        if (request is null) return Invalid("A JSON body is required.");
        var (command, errors) = request.ToCommand();
        if (command is null) return Invalid([.. errors]);
        parsed.Value = command;

        var result = await booking.BookAsync(command, ct);
        BookingLog.Entry Entry(string outcome, string code, Guid? appointmentId = null, Guid? bayId = null, Guid? technicianId = null) =>
            new(outcome, code, result.Retries, command.DealershipId, command.VehicleId, command.ServiceTypeId,
                command.StartAt.ToUniversalTime(), appointmentId, bayId, technicianId);

        return result switch
        {
            BookingResult.Booked b => (
                Results.Created($"/appointments/{b.Appointment.Id}", AppointmentResponse.From(new AppointmentView(b.Appointment, b.Dealership))),
                Entry("booked", "", b.Appointment.Id, b.Appointment.BayId, b.Appointment.TechnicianId)),
            BookingResult.NotFound n => (Problems.NotFound(n.Resource, n.Id), Entry("rejected", "not_found")),
            BookingResult.Rejected r => (Problems.Unprocessable(r.Code), Entry("rejected", r.Code)),
            BookingResult.Conflict c => (Problems.NoAvailability(c.Alternatives), Entry("conflict", BookingErrorCodes.NoAvailability)),
            var other => throw new InvalidOperationException($"Unhandled booking result {other.GetType().Name}."),
        };
    }

    private static async Task<IResult> GetAsync(string id, AppointmentService appointments, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var appointmentId)) return Problems.BadRequest(["id must be a GUID."]);
        var view = await appointments.GetAsync(appointmentId, ct);
        return view is null ? Problems.NotFound("appointment", appointmentId) : Results.Ok(AppointmentResponse.From(view));
    }
}
