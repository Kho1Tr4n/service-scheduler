using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>A database error other than 23P01 is not retried: 500 ProblemDetails and an "error" log line.</summary>
[Collection(PostgresCollection.Name)]
public class BookingErrorTests(PostgresFixture db)
{
    private sealed class BrokenWriter : IAppointmentWriter
    {
        public int Calls;
        public Task InsertAsync(Appointment appointment, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("simulated database failure");
        }

        public Task<bool> CancelAsync(Guid appointmentId, DateTimeOffset cancelledAt, CancellationToken ct) =>
            throw new InvalidOperationException("simulated database failure");
    }

    [Fact]
    public async Task AC14a_AC26_NonExclusionErrorOnInsert_Returns500OnceAndLogsError()
    {
        var writer = new BrokenWriter();
        await using var api = await CreateAsync(db, s => s.Replace(ServiceDescriptor.Scoped<IAppointmentWriter>(_ => writer)));

        var response = await api.BookAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, writer.Calls); // not retried
        var log = Assert.Single(api.Logs.WithEventId(2000));
        Assert.Equal(LogLevel.Error, log.Level);
        Assert.Equal("error", log.State["Outcome"]);
        Assert.Equal(api.D.DealershipId, log.State["DealershipId"]);
    }
}
