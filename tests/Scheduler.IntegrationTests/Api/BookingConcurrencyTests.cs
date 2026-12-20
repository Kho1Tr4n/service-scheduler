using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.Infrastructure.Scheduling;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>ADR 0001 / AC-15: parallel requests for the only free bay and technician.</summary>
[Collection(PostgresCollection.Name)]
public class BookingConcurrencyTests(PostgresFixture db)
{
    private const int Requests = 20;
    private const int SlotTakenRetryEventId = 2001;
    private static readonly TimeSpan BarrierTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Deterministic: a test-only wrapper holds every request after it has read the existing appointments,
    /// until all 20 have read. All 20 then see the slot as free, so only the exclusion constraint can stop
    /// the losers. Production code is unchanged; the wrapper is registered only in this test.
    /// </summary>
    [Fact]
    public async Task AC15_TwentyRequestsAllPastTheAvailabilityRead_OneWins_LosersStoppedBy23P01()
    {
        var barrier = new ReadBarrier(Requests, BarrierTimeout);
        await using var api = await CreateAsync(db, s => s.Replace(ServiceDescriptor.Scoped<ISchedulingReadStore>(sp =>
            new BarrierReadStore(ActivatorUtilities.CreateInstance<EfSchedulingReadStore>(sp), barrier))));
        await OnlyBayAAndTechnicianAAsync(api);

        var responses = await SendInParallelAsync(api);

        Assert.True(barrier.AllArrived,
            $"Only {barrier.Arrived} of {Requests} requests reached the availability read within {BarrierTimeout.TotalSeconds} s; the test cannot prove anything.");
        await AssertOneWinnerAsync(api, responses);
        Assert.Equal(Requests - 1, api.Logs.WithEventId(SlotTakenRetryEventId).Count); // every loser was stopped by 23P01
    }

    /// <summary>No wrapper: requests released at once. Outcome only; whether 23P01 fires depends on timing.</summary>
    [Fact]
    public async Task AC15_TwentyParallelRequestsReleasedAtOnce_ExactlyOne201AndNineteen409()
    {
        await using var api = await CreateAsync(db);
        await OnlyBayAAndTechnicianAAsync(api);

        await AssertOneWinnerAsync(api, await SendInParallelAsync(api));
    }

    private static Task OnlyBayAAndTechnicianAAsync(BookingApi api) => api.ChangeAsync(async ctx =>
    {
        (await ctx.Bays.FindAsync(api.D.BayB))!.IsActive = false;
        (await ctx.Technicians.FindAsync(api.D.TechnicianB))!.IsActive = false;
    });

    /// <summary>All requests wait on one gate and are released together (no sleeps).</summary>
    private static async Task<HttpResponseMessage[]> SendInParallelAsync(BookingApi api)
    {
        await api.BookAsync(Monday0900.AddMinutes(5)); // warm-up (422, never reaches the read) so startup does not serialize the real requests
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, Requests).Select(async _ =>
        {
            await gate.Task;
            return await api.BookAsync();
        }).ToList();
        gate.SetResult();
        return await Task.WhenAll(requests);
    }

    private async Task AssertOneWinnerAsync(BookingApi api, HttpResponseMessage[] responses)
    {
        var statuses = responses.Select(r => r.StatusCode).ToList();
        if (statuses.Count(s => s == HttpStatusCode.Created) != 1 || statuses.Count(s => s == HttpStatusCode.Conflict) != Requests - 1)
            Assert.Fail(await DescribeAsync(api, responses));
        foreach (var conflict in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
            Assert.Equal("no_availability", (await JsonAsync(conflict)).GetProperty("code").GetString());

        await using var check = db.CreateDbContext();
        Assert.Equal(1, await check.Appointments.CountAsync(a =>
            a.BayId == api.D.BayA && a.StartAt == Monday0900 && a.Status != AppointmentStatus.Cancelled));
    }

    /// <summary>Every status and body, plus errors the API logged, so a failure explains itself.</summary>
    private static async Task<string> DescribeAsync(BookingApi api, HttpResponseMessage[] responses)
    {
        var lines = new List<string> { $"Expected 1 x 201 and {Requests - 1} x 409. Responses:" };
        for (var i = 0; i < responses.Length; i++)
            lines.Add($"  [{i}] {(int)responses[i].StatusCode} {await responses[i].Content.ReadAsStringAsync()}");
        lines.Add("Errors logged by the API:");
        lines.AddRange(api.Logs.Entries.Where(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Error)
            .Select(e => $"  {e.Category}: {e.Message} | {e.Exception?.GetType().Name}: {e.Exception?.Message}"));
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Releases everyone once <c>expected</c> callers have arrived, or after the timeout (never hangs).</summary>
    private sealed class ReadBarrier(int expected, TimeSpan timeout)
    {
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public int Arrived => Volatile.Read(ref _arrived);
        public bool AllArrived => _all.Task.IsCompleted;

        public async Task ArriveAndWaitAsync()
        {
            if (Interlocked.Increment(ref _arrived) == expected)
                _all.TrySetResult();
            await Task.WhenAny(_all.Task, Task.Delay(timeout)); // on timeout: continue, and the test fails on AllArrived
        }
    }

    private sealed class BarrierReadStore(ISchedulingReadStore inner, ReadBarrier barrier) : ISchedulingReadStore
    {
        public async Task<IReadOnlyList<Appointment>> GetActiveAppointmentsAsync(IReadOnlyCollection<Guid> bayIds,
            IReadOnlyCollection<Guid> technicianIds, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
        {
            var result = await inner.GetActiveAppointmentsAsync(bayIds, technicianIds, from, to, ct);
            await barrier.ArriveAndWaitAsync(); // after the read, before any insert
            return result;
        }

        public Task<Dealership?> GetDealershipAsync(Guid id, CancellationToken ct) => inner.GetDealershipAsync(id, ct);
        public Task<Vehicle?> GetVehicleAsync(Guid id, CancellationToken ct) => inner.GetVehicleAsync(id, ct);
        public Task<ServiceType?> GetServiceTypeAsync(Guid id, CancellationToken ct) => inner.GetServiceTypeAsync(id, ct);
        public Task<bool> IsVehicleTypeSupportedAsync(Guid s, Guid v, CancellationToken ct) => inner.IsVehicleTypeSupportedAsync(s, v, ct);
        public Task<IReadOnlyList<Bay>> GetActiveBaysAsync(Guid d, CancellationToken ct) => inner.GetActiveBaysAsync(d, ct);
        public Task<IReadOnlyList<TechnicianWithSkills>> GetActiveTechniciansWithSkillAsync(Guid d, Guid s, CancellationToken ct) =>
            inner.GetActiveTechniciansWithSkillAsync(d, s, ct);
        public Task<Appointment?> GetAppointmentAsync(Guid id, CancellationToken ct) => inner.GetAppointmentAsync(id, ct);
        public Task<Dealership?> GetDealershipOfBayAsync(Guid bayId, CancellationToken ct) => inner.GetDealershipOfBayAsync(bayId, ct);
    }
}
