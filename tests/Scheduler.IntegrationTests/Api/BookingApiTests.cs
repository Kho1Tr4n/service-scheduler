using System.Net;
using Microsoft.EntityFrameworkCore;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Api.BookingApi;

namespace Scheduler.IntegrationTests.Api;

/// <summary>POST /appointments and GET /appointments/{id} against the real API and database: every error-table row.</summary>
[Collection(PostgresCollection.Name)]
public class BookingApiTests(PostgresFixture db)
{
    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await JsonAsync(response);
        Assert.Equal((int)status, body.GetProperty("status").GetInt32());
        if (code is null)
            Assert.False(body.TryGetProperty("code", out _));
        else
            Assert.Equal(code, body.GetProperty("code").GetString());
    }

    // ---- AC-1 ----

    [Fact]
    public async Task AC1_ValidBooking_Returns201WithLocationAndConfirmedAppointment()
    {
        await using var api = await CreateAsync(db);

        var response = await api.BookAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonAsync(response);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal($"/appointments/{id}", response.Headers.Location?.OriginalString);
        Assert.Equal("Confirmed", body.GetProperty("status").GetString());
        Assert.Equal(Monday0900, body.GetProperty("startAt").GetDateTimeOffset());
        Assert.Equal(Monday0900.AddMinutes(60), body.GetProperty("endAt").GetDateTimeOffset());
        Assert.Equal(89.00m, body.GetProperty("price").GetDecimal());
        Assert.Equal(api.D.DealershipId, body.GetProperty("dealershipId").GetGuid());
        Assert.Equal("2030-01-07T09:00:00+00:00", body.GetProperty("localStartAt").GetString());
    }

    [Fact]
    public async Task AC1_PriceIsCopied_LaterPriceChangeDoesNotAffectTheBooking()
    {
        await using var api = await CreateAsync(db);
        var id = (await JsonAsync(await api.BookAsync())).GetProperty("id").GetGuid();

        await api.ChangeAsync(async ctx => (await ctx.ServiceTypes.FindAsync(api.D.ServiceTypeId))!.Price = 150m);

        await using var check = db.CreateDbContext();
        Assert.Equal(89.00m, (await check.Appointments.FindAsync(id))!.Price);
    }

    // ---- AC-2 ----

    [Theory]
    [InlineData("""{"vehicleId":"VEH","serviceTypeId":"SVC","startAt":"2030-01-07T09:00:00Z"}""")]                          // missing dealershipId
    [InlineData("""{"dealershipId":"not-a-guid","vehicleId":"VEH","serviceTypeId":"SVC","startAt":"2030-01-07T09:00:00Z"}""")]
    [InlineData("""{"dealershipId":"DLR","vehicleId":"VEH","serviceTypeId":"SVC"}""")]                                      // missing startAt
    [InlineData("""{"dealershipId":"DLR","vehicleId":"VEH","serviceTypeId":"SVC","startAt":"2030-01-07T09:00:00"}""")]      // no offset
    [InlineData("""{"dealershipId":"DLR","vehicleId":"VEH","serviceTypeId":"SVC","startAt":"tomorrow"}""")]
    [InlineData("""{"dealershipId":"DLR","vehicleId":"VEH","serviceTypeId":"SVC","startAt":12}""")]
    [InlineData("""{ this is not json""")]
    [InlineData("")]
    public async Task AC2_MalformedRequest_Returns400(string template)
    {
        await using var api = await CreateAsync(db);
        var json = template.Replace("DLR", api.D.DealershipId.ToString()).Replace("VEH", api.D.VehicleId.ToString())
            .Replace("SVC", api.D.ServiceTypeId.ToString());

        await AssertProblemAsync(await api.PostRawAsync(json), HttpStatusCode.BadRequest, null);
    }

    // ---- AC-3 ----

    [Theory]
    [InlineData("dealership")]
    [InlineData("vehicle")]
    [InlineData("serviceType")]
    public async Task AC3_UnknownId_Returns404(string unknown)
    {
        await using var api = await CreateAsync(db);

        var response = await api.BookAsync(
            dealershipId: unknown == "dealership" ? Guid.NewGuid() : null,
            vehicleId: unknown == "vehicle" ? Guid.NewGuid() : null,
            serviceTypeId: unknown == "serviceType" ? Guid.NewGuid() : null);

        await AssertProblemAsync(response, HttpStatusCode.NotFound, null);
    }

    // ---- AC-4 .. AC-8: 422 rows ----

    [Fact]
    public async Task AC4_StartInPast_Returns422StartInPast()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.BookAsync(Now.AddHours(-1)), HttpStatusCode.UnprocessableEntity, "start_in_past");
    }

    [Fact]
    public async Task AC5_OffGrid_Returns422OffGridStartTime()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.BookAsync(Monday0900.AddMinutes(5)), HttpStatusCode.UnprocessableEntity, "off_grid_start_time");
    }

    [Fact]
    public async Task AC6_OutsideOpeningHours_Returns422()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.BookAsync(Monday0900.AddHours(8).AddMinutes(30)), // 17:30, ends 18:30
            HttpStatusCode.UnprocessableEntity, "outside_opening_hours");
    }

    [Fact]
    public async Task AC7_VehicleTypeNotSupported_Returns422()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx => ctx.ServiceTypeVehicleTypes.Remove(
            await ctx.ServiceTypeVehicleTypes.SingleAsync(x => x.ServiceTypeId == api.D.ServiceTypeId)));

        await AssertProblemAsync(await api.BookAsync(), HttpStatusCode.UnprocessableEntity, "vehicle_type_not_supported");
    }

    [Fact]
    public async Task AC8_NoActiveSkilledTechnician_Returns422ServiceNotOffered()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx =>
        {
            (await ctx.Technicians.FindAsync(api.D.TechnicianA))!.IsActive = false;
            ctx.TechnicianSkills.Remove(await ctx.TechnicianSkills.SingleAsync(s => s.TechnicianId == api.D.TechnicianB));
        });

        await AssertProblemAsync(await api.BookAsync(), HttpStatusCode.UnprocessableEntity, "service_not_offered");
    }

    // ---- AC-9 ----

    [Fact]
    public async Task AC9_PastAndOffGrid_Returns422StartInPast()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.BookAsync(Now.AddMinutes(-7)), HttpStatusCode.UnprocessableEntity, "start_in_past");
    }

    [Fact]
    public async Task AC9_UnknownVehicleAndPastStart_Returns404()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.BookAsync(Now.AddDays(-1), vehicleId: Guid.NewGuid()), HttpStatusCode.NotFound, null);
    }

    // ---- AC-10 / AC-11 ----

    [Fact]
    public async Task AC10_InactiveBayAndTechnician_AreNeverAssigned()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx =>
        {
            (await ctx.Bays.FindAsync(api.D.BayA))!.IsActive = false;
            (await ctx.Technicians.FindAsync(api.D.TechnicianA))!.IsActive = false;
        });

        var body = await JsonAsync(await api.BookAsync());

        Assert.Equal(api.D.BayB, body.GetProperty("bayId").GetGuid());
        Assert.Equal(api.D.TechnicianB, body.GetProperty("technicianId").GetGuid());
    }

    [Fact]
    public async Task AC10_TechnicianWithoutSkill_IsNeverAssigned()
    {
        await using var api = await CreateAsync(db);
        await api.ChangeAsync(async ctx =>
            ctx.TechnicianSkills.Remove(await ctx.TechnicianSkills.SingleAsync(s => s.TechnicianId == api.D.TechnicianA)));

        var body = await JsonAsync(await api.BookAsync());

        Assert.Equal(api.D.TechnicianB, body.GetProperty("technicianId").GetGuid());
    }

    [Fact]
    public async Task AC11_TechnicianWithFewerBookedMinutesThatDay_IsAssigned()
    {
        await using var api = await CreateAsync(db);
        // Whichever technician has the lower id gets an earlier booking, so the tie-break alone would pick the other one wrongly.
        var (busy, free) = api.D.TechnicianA.CompareTo(api.D.TechnicianB) < 0
            ? (api.D.TechnicianA, api.D.TechnicianB) : (api.D.TechnicianB, api.D.TechnicianA);
        await api.InsertAsync(api.D.Appointment(api.D.BayA, busy, Monday0900.AddHours(-1)));   // 08:00-09:00

        var body = await JsonAsync(await api.BookAsync());

        Assert.Equal(free, body.GetProperty("technicianId").GetGuid());
    }

    // ---- AC-12 ----

    [Fact]
    public async Task AC12_RequestedDealershipFull_OtherDealershipFree_Returns409NotACrossDealershipPair()
    {
        await using var api = await CreateAsync(db);
        await TestDealership.CreateAsync(db); // a second dealership with free bays and technicians
        await api.InsertAsync(
            api.D.Appointment(api.D.BayA, api.D.TechnicianA, Monday0900),
            api.D.Appointment(api.D.BayB, api.D.TechnicianB, Monday0900));

        await AssertProblemAsync(await api.BookAsync(), HttpStatusCode.Conflict, "no_availability");
    }

    [Fact]
    public async Task AC12_BookedBayAndTechnician_BelongToTheRequestedDealership()
    {
        await using var api = await CreateAsync(db);
        await TestDealership.CreateAsync(db);

        var body = await JsonAsync(await api.BookAsync());

        await using var check = db.CreateDbContext();
        var bay = await check.Bays.FindAsync(body.GetProperty("bayId").GetGuid());
        var tech = await check.Technicians.FindAsync(body.GetProperty("technicianId").GetGuid());
        Assert.Equal(api.D.DealershipId, bay!.DealershipId);
        Assert.Equal(api.D.DealershipId, tech!.DealershipId);
    }

    // ---- AC-13 ----

    [Fact]
    public async Task AC13_NoFreePair_Returns409NoAvailabilityWithAlternativesList()
    {
        await using var api = await CreateAsync(db);
        await api.InsertAsync(
            api.D.Appointment(api.D.BayA, api.D.TechnicianA, Monday0900.AddMinutes(-30)),
            api.D.Appointment(api.D.BayB, api.D.TechnicianB, Monday0900.AddMinutes(30)));

        var response = await api.BookAsync();

        await AssertProblemAsync(response, HttpStatusCode.Conflict, "no_availability");
        Assert.Equal(System.Text.Json.JsonValueKind.Array, (await JsonAsync(response)).GetProperty("alternatives").ValueKind);
    }

    // ---- AC-16 ----

    [Fact]
    public async Task AC16_GetBookedAppointment_Returns200WithSameData()
    {
        await using var api = await CreateAsync(db);
        var booked = await JsonAsync(await api.BookAsync());
        var id = booked.GetProperty("id").GetGuid();

        var response = await api.Client.GetAsync($"/appointments/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal(booked.GetProperty("bayId").GetGuid(), body.GetProperty("bayId").GetGuid());
        Assert.Equal("Confirmed", body.GetProperty("status").GetString());
        Assert.Equal(api.D.DealershipId, body.GetProperty("dealershipId").GetGuid());
    }

    [Fact]
    public async Task AC16_GetUnknownAppointment_Returns404()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.Client.GetAsync($"/appointments/{Guid.NewGuid()}"), HttpStatusCode.NotFound, null);
    }

    [Fact]
    public async Task AC16_GetWithMalformedId_Returns400()
    {
        await using var api = await CreateAsync(db);
        await AssertProblemAsync(await api.Client.GetAsync("/appointments/not-a-guid"), HttpStatusCode.BadRequest, null);
    }
}
