using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>
/// AC-26: exactly one BookingAttempt entry (EventId 2000) per POST /appointments, with ids and outcome only.
/// Assertions use the event id and named fields, never the message text.
/// </summary>
[Collection(PostgresCollection.Name)]
public class BookingLogTests(PostgresFixture db)
{
    private const int BookingAttempt = 2000;

    private static readonly string[] AllowedFields =
    [
        "Outcome", "ErrorCode", "Retries", "DealershipId", "VehicleId", "ServiceTypeId", "StartAt",
        "AppointmentId", "BayId", "TechnicianId", "ElapsedMs", "{OriginalFormat}",
    ];

    private static CapturedLog Single(BookingApi api) => Assert.Single(api.Logs.WithEventId(BookingAttempt));

    [Fact]
    public async Task AC26_Booked_LogsOutcomeBookedWithIds()
    {
        await using var api = await CreateAsync(db);
        var id = (await JsonAsync(await api.BookAsync())).GetProperty("id").GetGuid();

        var log = Single(api);

        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Equal("booked", log.State["Outcome"]);
        Assert.Equal("", log.State["ErrorCode"]);
        Assert.Equal(0, log.State["Retries"]);
        Assert.Equal(id, log.State["AppointmentId"]);
        Assert.Equal(api.D.DealershipId, log.State["DealershipId"]);
        Assert.Equal(api.D.VehicleId, log.State["VehicleId"]);
        Assert.NotNull(log.State["BayId"]);
        Assert.NotNull(log.State["TechnicianId"]);
    }

    [Fact]
    public async Task AC26_Rule422_LogsOutcomeRejectedWithCode()
    {
        await using var api = await CreateAsync(db);
        await api.BookAsync(Monday0900.AddMinutes(5));

        var log = Single(api);

        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("off_grid_start_time", log.State["ErrorCode"]);
        Assert.Null(log.State["AppointmentId"]);
    }

    [Fact]
    public async Task AC26_Conflict409_LogsOutcomeConflictWithCode()
    {
        await using var api = await CreateAsync(db);
        await api.InsertAsync(
            api.D.Appointment(api.D.BayA, api.D.TechnicianA, Monday0900),
            api.D.Appointment(api.D.BayB, api.D.TechnicianB, Monday0900));

        await api.BookAsync();

        var log = Single(api);
        Assert.Equal("conflict", log.State["Outcome"]);
        Assert.Equal("no_availability", log.State["ErrorCode"]);
        Assert.Equal(0, log.State["Retries"]);
    }

    [Fact]
    public async Task AC26_NotFound404_LogsOutcomeRejectedNotFound()
    {
        await using var api = await CreateAsync(db);
        await api.BookAsync(vehicleId: Guid.NewGuid());

        var log = Single(api);
        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("not_found", log.State["ErrorCode"]);
    }

    [Fact]
    public async Task AC26_MalformedBody_StillLogsExactlyOneLine()
    {
        await using var api = await CreateAsync(db);
        await api.PostRawAsync("{ not json");

        var log = Single(api);
        Assert.Equal("rejected", log.State["Outcome"]);
        Assert.Equal("invalid_request", log.State["ErrorCode"]);
        Assert.Null(log.State["DealershipId"]);
    }

    [Fact]
    public async Task AC26_LogContainsOnlyIdFields_NoCustomerNamePhoneOrEmail()
    {
        await using var api = await CreateAsync(db);
        const string name = "Pii Test Customer", phone = "+44 7999 123456", email = "pii.test@example.com";
        await api.ChangeAsync(async ctx =>
        {
            var vehicle = await ctx.Vehicles.SingleAsync(v => v.Id == api.D.VehicleId);
            var customer = await ctx.Customers.SingleAsync(c => c.Id == vehicle.CustomerId);
            (customer.Name, customer.Phone, customer.Email) = (name, phone, email);
        });

        await api.BookAsync();                              // booked
        await api.BookAsync(Monday0900.AddMinutes(5));      // rejected

        Assert.Equal(2, api.Logs.WithEventId(BookingAttempt).Count);
        Assert.All(api.Logs.WithEventId(BookingAttempt), e => Assert.Subset(AllowedFields.ToHashSet(), e.State.Keys.ToHashSet()));
        foreach (var entry in api.Logs.Entries) // every log line, from any category
        {
            var text = entry.Message + " " + string.Join(" ", entry.State.Values);
            Assert.DoesNotContain(name, text);
            Assert.DoesNotContain(phone, text);
            Assert.DoesNotContain(email, text);
        }
    }
}
