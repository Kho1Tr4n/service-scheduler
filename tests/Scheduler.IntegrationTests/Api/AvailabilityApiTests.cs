using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>GET /dealerships/{id}/availability against the real API and database (AC-20, AC-21).</summary>
[Collection(PostgresCollection.Name)]
public class AvailabilityApiTests(PostgresFixture db)
{
    private static Task<HttpResponseMessage> GetAsync(BookingApi api, string? date = "2030-01-07", Guid? dealershipId = null,
        string? serviceTypeId = null)
    {
        var query = new List<string>();
        if (serviceTypeId != "") query.Add($"serviceTypeId={serviceTypeId ?? api.D.ServiceTypeId.ToString()}");
        if (date is not null) query.Add($"date={date}");
        return api.Client.GetAsync($"/dealerships/{dealershipId ?? api.D.DealershipId}/availability?{string.Join("&", query)}");
    }

    private static async Task<List<DateTimeOffset>> StartTimesAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("startTimes").EnumerateArray().Select(e => e.GetDateTimeOffset()).ToList();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    // ---- AC-20 ----

    [Fact]
    public async Task AC20_FreeDay_Returns200WithGridStartTimesAndContext()
    {
        await using var api = await CreateAsync(db);

        var response = await GetAsync(api);

        var body = await JsonAsync(response);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(api.D.DealershipId, body.GetProperty("dealershipId").GetGuid());
        Assert.Equal("2030-01-07", body.GetProperty("date").GetString());
        Assert.Equal("Europe/London", body.GetProperty("timezone").GetString());
        var starts = body.GetProperty("startTimes").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Equal(37, starts.Count);                         // 08:00 .. 17:00 for a 60-minute service
        Assert.Equal("2030-01-07T08:00:00+00:00", starts[0]);
        Assert.Equal("2030-01-07T17:00:00+00:00", starts[^1]);
    }

    [Fact]
    public async Task AC20_BookedSlotWithOnlyPairBusy_IsNotListed_AndCancellingFreesIt()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx =>
        {
            (await ctx.Bays.FindAsync(api.D.BayB))!.IsActive = false;
            (await ctx.Technicians.FindAsync(api.D.TechnicianB))!.IsActive = false;
        });
        var id = (await JsonAsync(await api.BookAsync())).GetProperty("id").GetGuid(); // [09:00, 10:00)

        var busy = await StartTimesAsync(await GetAsync(api));
        Assert.Contains(Monday0900.AddHours(-1), busy);           // 08:00 ends at 09:00
        Assert.DoesNotContain(Monday0900.AddMinutes(-45), busy);  // 08:15 overlaps
        Assert.DoesNotContain(Monday0900, busy);
        Assert.Contains(Monday0900.AddHours(1), busy);            // 10:00 starts as it ends

        await api.Client.PostAsync($"/appointments/{id}/cancel", null);
        Assert.Contains(Monday0900, await StartTimesAsync(await GetAsync(api)));
    }

    [Fact]
    public async Task AC20_StartsAtOrBeforeNow_AreNotListed()
    {
        await using var api = await CreateAsync(db);
        api.Clock.SetUtcNow(Monday0900);

        Assert.Equal(Monday0900.AddMinutes(15), (await StartTimesAsync(await GetAsync(api)))[0]);
    }

    [Fact]
    public async Task AC20_SummerDate_StartTimesUseBritishSummerTimeOffset()
    {
        await using var api = await CreateAsync(db);

        var response = await GetAsync(api, "2030-07-01");

        var first = (await JsonAsync(response)).GetProperty("startTimes")[0].GetString();
        Assert.Equal("2030-07-01T08:00:00+01:00", first);
    }

    // ---- AC-21 ----

    [Fact]
    public async Task AC21_NoActiveSkilledTechnician_Returns200WithEmptyList()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx => ctx.TechnicianSkills.RemoveRange(
            await ctx.TechnicianSkills.Where(s => s.SkillId == api.D.SkillId).ToListAsync()));

        Assert.Empty(await StartTimesAsync(await GetAsync(api)));
    }

    [Fact]
    public async Task AC21_UnknownDealership_Returns404()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await GetAsync(api, dealershipId: Guid.NewGuid()), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AC21_UnknownServiceType_Returns404()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await GetAsync(api, serviceTypeId: Guid.NewGuid().ToString()), HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(null, null)]              // missing date
    [InlineData("07/01/2030", null)]      // wrong date format
    [InlineData("2030-02-30", null)]      // impossible date
    [InlineData("2030-01-07", "")]        // missing serviceTypeId
    [InlineData("2030-01-07", "abc")]     // malformed serviceTypeId
    public async Task AC21_MissingOrMalformedQuery_Returns400(string? date, string? serviceTypeId)
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await GetAsync(api, date, serviceTypeId: serviceTypeId), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AC21_MalformedDealershipId_Returns400()
    {
        await using var api = await CreateAsync(db);
        var response = await api.Client.GetAsync($"/dealerships/not-a-guid/availability?serviceTypeId={api.D.ServiceTypeId}&date=2030-01-07");
        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
    }
}
