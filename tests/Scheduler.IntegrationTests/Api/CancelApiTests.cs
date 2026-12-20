using System.Net;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>POST /appointments/{id}/cancel against the real API and database.</summary>
[Collection(PostgresCollection.Name)]
public class CancelApiTests(PostgresFixture db)
{
    private static async Task<Guid> BookAsync(BookingApi api)
    {
        var response = await api.BookAsync();
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> CancelAsync(BookingApi api, string id) =>
        api.Client.PostAsync($"/appointments/{id}/cancel", content: null);

    // ---- AC-17 ----

    [Fact]
    public async Task AC17_CancelFutureAppointment_Returns200Cancelled_AndPersists()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);

        var response = await CancelAsync(api, id.ToString());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal(Now, body.GetProperty("cancelledAt").GetDateTimeOffset());

        await using var check = db.CreateDbContext();
        var stored = await check.Appointments.FindAsync(id);
        Assert.Equal(AppointmentStatus.Cancelled, stored!.Status);
        Assert.Equal(Now, stored.CancelledAt);
    }

    [Fact]
    public async Task AC17_AfterCancel_TheSameSlotCanBeBookedAgain()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx => // exactly one bay and technician, so a re-booking needs the freed slot
        {
            (await ctx.Bays.FindAsync(api.D.BayB))!.IsActive = false;
            (await ctx.Technicians.FindAsync(api.D.TechnicianB))!.IsActive = false;
        });
        var first = await BookAsync(api);
        Assert.Equal(HttpStatusCode.Conflict, (await api.BookAsync()).StatusCode);

        await CancelAsync(api, first.ToString());
        var again = await api.BookAsync();

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.NotEqual(first, (await JsonAsync(again)).GetProperty("id").GetGuid());
    }

    // ---- AC-18 ----

    [Fact]
    public async Task AC18_CancelTwice_SecondReturns200WithUnchangedState()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);
        await CancelAsync(api, id.ToString());
        api.Clock.Advance(TimeSpan.FromMinutes(10));

        var response = await CancelAsync(api, id.ToString());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal("Cancelled", body.GetProperty("status").GetString());
        Assert.Equal(Now, body.GetProperty("cancelledAt").GetDateTimeOffset()); // first cancel's time, not now
    }

    // ---- AC-19 ----

    [Fact]
    public async Task AC19_CancelStartedAppointment_Returns422AppointmentInPast_AndKeepsIt()
    {
        await using var api = await CreateAsync(db);
        var id = await BookAsync(api);
        api.Clock.SetUtcNow(Monday0900.AddMinutes(15)); // the service has started

        var response = await CancelAsync(api, id.ToString());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("appointment_in_past", (await JsonAsync(response)).GetProperty("code").GetString());
        await using var check = db.CreateDbContext();
        Assert.Equal(AppointmentStatus.Confirmed, (await check.Appointments.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task AC19_CancelUnknownAppointment_Returns404()
    {
        await using var api = await CreateAsync(db);
        var response = await CancelAsync(api, Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task AC19_CancelWithMalformedId_Returns400()
    {
        await using var api = await CreateAsync(db);
        var response = await CancelAsync(api, "not-a-guid");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
