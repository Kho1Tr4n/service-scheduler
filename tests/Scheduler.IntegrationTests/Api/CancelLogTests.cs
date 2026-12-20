using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>
/// AC-28: exactly one CancelAttempt entry (EventId 2002) per cancel request, with appointment id and outcome only.
/// Assertions use the event id and named fields, never the message text.
/// </summary>
[Collection(PostgresCollection.Name)]
public class CancelLogTests(PostgresFixture db)
{
    private const int CancelAttempt = 2002;
    private static readonly HashSet<string> AllowedFields = ["AppointmentId", "Outcome", "ErrorCode", "ElapsedMs", "{OriginalFormat}"];

    private static async Task<Guid> BookAsync(BookingApi api) => (await JsonAsync(await api.BookAsync())).GetProperty("id").GetGuid();
    private static Task<HttpResponseMessage> CancelAsync(BookingApi api, string id) => api.Client.PostAsync($"/appointments/{id}/cancel", null);

    private static CapturedLog Single(BookingApi api)
    {
        var log = Assert.Single(api.Logs.WithEventId(CancelAttempt));
        Assert.Subset(AllowedFields, log.State.Keys.ToHashSet());
        return log;
    }

    [Fact]
    public async Task AC28_Cancelled_LogsOutcomeCancelled()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);
        await CancelAsync(api, id.ToString());

        var log = Single(api);
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Equal(id, log.State["AppointmentId"]);
        Assert.Equal("cancelled", log.State["Outcome"]);
        Assert.Equal("", log.State["ErrorCode"]);
    }

    [Fact]
    public async Task AC28_AlreadyCancelled_LogsOutcomeAlreadyCancelled()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);
        await CancelAsync(api, id.ToString());
        await CancelAsync(api, id.ToString());

        var logs = api.Logs.WithEventId(CancelAttempt);
        Assert.Equal(2, logs.Count);
        Assert.Equal("already_cancelled", logs[1].State["Outcome"]);
        Assert.Equal("", logs[1].State["ErrorCode"]);
    }

    [Fact]
    public async Task AC28_Started_LogsRejectedAppointmentInPast()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);
        api.Clock.SetUtcNow(Monday0900);
        await CancelAsync(api, id.ToString());

        var log = Single(api);
        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("appointment_in_past", log.State["ErrorCode"]);
    }

    [Fact]
    public async Task AC28_Unknown_LogsRejectedNotFound()
    {
        await using var api = await CreateAsync(db);
        var id = Guid.NewGuid();
        await CancelAsync(api, id.ToString());

        var log = Single(api);
        Assert.Equal(id, log.State["AppointmentId"]);
        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("not_found", log.State["ErrorCode"]);
    }

    [Fact]
    public async Task AC28_MalformedId_LogsRejectedInvalidRequestWithoutId()
    {
        await using var api = await CreateAsync(db);
        await CancelAsync(api, "not-a-guid");

        var log = Single(api);
        Assert.Null(log.State["AppointmentId"]);
        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("invalid_request", log.State["ErrorCode"]);
    }

    private sealed class BrokenCancelWriter(IAppointmentWriter inner) : IAppointmentWriter
    {
        public Task InsertAsync(Appointment appointment, CancellationToken ct) => inner.InsertAsync(appointment, ct);
        public Task<bool> CancelAsync(Guid appointmentId, DateTimeOffset cancelledAt, CancellationToken ct) =>
            throw new InvalidOperationException("simulated database failure");
    }

    [Fact]
    public async Task AC28_DatabaseError_Returns500AndLogsError()
    {
        await using var api = await CreateAsync(db, s => s.Replace(ServiceDescriptor.Scoped<IAppointmentWriter>(sp =>
            new BrokenCancelWriter(ActivatorUtilities.CreateInstance<Scheduler.Infrastructure.Scheduling.EfAppointmentWriter>(sp)))));
        var id = await BookAsync(api);

        var response = await CancelAsync(api, id.ToString());

        Assert.Equal(System.Net.HttpStatusCode.InternalServerError, response.StatusCode);
        var log = Single(api);
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Equal(id, log.State["AppointmentId"]);
        Assert.Equal("error", log.State["Outcome"]);
        Assert.Equal("internal_error", log.State["ErrorCode"]);
    }
}
