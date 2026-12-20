using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scheduler.Domain;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Infrastructure.TestDealership;

namespace Scheduler.IntegrationTests.Persistence;

/// <summary>ADR 0001: the database itself rejects overlapping non-cancelled appointments.</summary>
[Collection(PostgresCollection.Name)]
public class ExclusionConstraintTests(PostgresFixture db)
{
    [Fact]
    public async Task AC3_OverlappingAppointmentsOnSameBay_DifferentTechnicians_FailWithNoBayOverlap()
    {
        var d = await CreateAsync(db);
        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900));

        var error = await InsertExpectingViolationAsync(d.Appointment(d.BayA, d.TechnicianB, Monday0900.AddMinutes(30)));

        Assert.Equal(PostgresErrorCodes.ExclusionViolation, error.SqlState); // 23P01
        Assert.Equal("no_bay_overlap", error.ConstraintName);
    }

    [Fact]
    public async Task AC4_OverlappingAppointmentsForSameTechnician_DifferentBays_FailWithNoTechnicianOverlap()
    {
        var d = await CreateAsync(db);
        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900));

        var error = await InsertExpectingViolationAsync(d.Appointment(d.BayB, d.TechnicianA, Monday0900.AddMinutes(30)));

        Assert.Equal(PostgresErrorCodes.ExclusionViolation, error.SqlState); // 23P01
        Assert.Equal("no_technician_overlap", error.ConstraintName);
    }

    [Fact]
    public async Task AC5_BackToBackAppointmentsOnSameBayAndTechnician_BothSucceed()
    {
        var d = await CreateAsync(db);

        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900));               // [09:00, 10:00)
        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900.AddHours(1)));   // [10:00, 11:00)

        Assert.Equal(2, await CountAsync(d));
    }

    [Fact]
    public async Task AC6_CancelledAppointment_DoesNotBlockOverlappingBookingOnSameBayAndTechnician()
    {
        var d = await CreateAsync(db);
        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900, status: AppointmentStatus.Cancelled));

        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900));

        Assert.Equal(2, await CountAsync(d));
    }

    [Fact]
    public async Task AC7_OverlappingAppointmentsOnDifferentBaysAndDifferentTechnicians_BothSucceed()
    {
        var d = await CreateAsync(db);

        await InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900));
        await InsertAsync(d.Appointment(d.BayB, d.TechnicianB, Monday0900));

        Assert.Equal(2, await CountAsync(d));
    }

    private async Task InsertAsync(Appointment appointment)
    {
        await using var context = db.CreateDbContext();
        context.Appointments.Add(appointment);
        await context.SaveChangesAsync();
    }

    private async Task<PostgresException> InsertExpectingViolationAsync(Appointment appointment)
    {
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(appointment));
        return Assert.IsType<PostgresException>(ex.InnerException);
    }

    private async Task<int> CountAsync(TestDealership d)
    {
        await using var context = db.CreateDbContext();
        return await context.Appointments.CountAsync(a => a.VehicleId == d.VehicleId);
    }
}
