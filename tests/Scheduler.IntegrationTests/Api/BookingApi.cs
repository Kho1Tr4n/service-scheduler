using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;
using Scheduler.IntegrationTests.Infrastructure;

namespace Scheduler.IntegrationTests.Api;

/// <summary>
/// Real API over a fresh <see cref="TestDealership"/> (London, 08:00-18:00, 2 bays, 2 skilled technicians,
/// 60-minute service at 89.00). "Now" is fixed at Monday 2030-01-07 06:00Z; London is on UTC in January.
/// </summary>
public sealed class BookingApi : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2030, 1, 7, 6, 0, 0, TimeSpan.Zero);
    public static readonly DateTimeOffset Monday0900 = TestDealership.Monday0900;

    private readonly ApiFactory _factory;

    public PostgresFixture Db { get; }
    public TestDealership D { get; }
    public FakeTimeProvider Clock { get; } = new(Now);
    public CapturingLoggerProvider Logs { get; } = new();
    public HttpClient Client { get; }

    private BookingApi(PostgresFixture db, TestDealership d, Action<IServiceCollection>? services)
    {
        Db = db;
        D = d;
        _factory = new ApiFactory(db.ConnectionString, "Testing", Clock, Logs, services);
        Client = _factory.CreateClient();
    }

    public static async Task<BookingApi> CreateAsync(PostgresFixture db, Action<IServiceCollection>? services = null) =>
        new(db, await TestDealership.CreateAsync(db), services);

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    public static string Iso(DateTimeOffset t) => t.ToString("yyyy-MM-ddTHH:mm:sszzz");

    public Task<HttpResponseMessage> BookAsync(DateTimeOffset? start = null, Guid? dealershipId = null, Guid? vehicleId = null, Guid? serviceTypeId = null) =>
        Client.PostAsJsonAsync("/appointments", new
        {
            dealershipId = dealershipId ?? D.DealershipId,
            vehicleId = vehicleId ?? D.VehicleId,
            serviceTypeId = serviceTypeId ?? D.ServiceTypeId,
            startAt = Iso(start ?? Monday0900),
        });

    public Task<HttpResponseMessage> PostRawAsync(string json) =>
        Client.PostAsync("/appointments", new StringContent(json, Encoding.UTF8, "application/json"));

    public async Task InsertAsync(params Appointment[] appointments)
    {
        await using var ctx = Db.CreateDbContext();
        ctx.AddRange(appointments);
        await ctx.SaveChangesAsync();
    }

    /// <summary>Changes test data directly in the database (e.g. deactivate a bay).</summary>
    public async Task ChangeAsync(Func<SchedulerDbContext, Task> change)
    {
        await using var ctx = Db.CreateDbContext();
        await change(ctx);
        await ctx.SaveChangesAsync();
    }

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
}
