using Microsoft.EntityFrameworkCore;
using Scheduler.Application.Scheduling;
using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;
using Scheduler.Infrastructure.Scheduling;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Infrastructure.TestDealership;

namespace Scheduler.IntegrationTests.Scheduling;

/// <summary>Context factory over the shared test container.</summary>
public sealed class FixtureContextFactory(PostgresFixture db) : IDbContextFactory<SchedulerDbContext>
{
    public SchedulerDbContext CreateDbContext() => db.CreateDbContext();
}

/// <summary>The real writer against real PostgreSQL: 23P01 translation and reuse after a failed insert.</summary>
[Collection(PostgresCollection.Name)]
public class EfAppointmentWriterTests(PostgresFixture db)
{
    private EfAppointmentWriter NewWriter() => new(new FixtureContextFactory(db));

    [Fact]
    public async Task AC14_OverlappingInsert_ThrowsSlotTakenWithConstraintName()
    {
        var d = await CreateAsync(db);
        var writer = NewWriter();
        await writer.InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900), default);

        var e = await Assert.ThrowsAsync<SlotTakenException>(() =>
            writer.InsertAsync(d.Appointment(d.BayA, d.TechnicianB, Monday0900.AddMinutes(30)), default));

        Assert.Equal(ExclusionConstraints.Bay, e.ConstraintName); // the constants must match the migration
    }

    [Fact]
    public async Task AC14_OverlappingInsertForSameTechnician_ThrowsSlotTakenWithTechnicianConstraintName()
    {
        var d = await CreateAsync(db);
        var writer = NewWriter();
        await writer.InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900), default);

        var e = await Assert.ThrowsAsync<SlotTakenException>(() =>
            writer.InsertAsync(d.Appointment(d.BayB, d.TechnicianA, Monday0900.AddMinutes(30)), default));

        Assert.Equal(ExclusionConstraints.Technician, e.ConstraintName); // the constants must match the migration
    }

    [Fact]
    public async Task AC14_SameWriterAfterSlotTaken_InsertsTheNextFreeCandidate()
    {
        var d = await CreateAsync(db);
        await NewWriter().InsertAsync(d.Appointment(d.BayA, d.TechnicianA, Monday0900), default);
        var writer = NewWriter();

        await Assert.ThrowsAsync<SlotTakenException>(() =>
            writer.InsertAsync(d.Appointment(d.BayA, d.TechnicianB, Monday0900), default));
        var next = d.Appointment(d.BayB, d.TechnicianB, Monday0900);
        await writer.InsertAsync(next, default);

        await using var check = db.CreateDbContext();
        var rows = await check.Appointments.Where(a => a.BayId == d.BayB || a.TechnicianId == d.TechnicianB).ToListAsync();
        Assert.Equal(next.Id, Assert.Single(rows).Id);
    }

    [Fact]
    public async Task AC17_Cancel_ConfirmedAppointment_SetsStatusAndTimeOnce()
    {
        var d = await CreateAsync(db);
        var a = d.Appointment(d.BayA, d.TechnicianA, Monday0900);
        var writer = NewWriter();
        await writer.InsertAsync(a, default);
        var first = Monday0900.AddHours(-2);

        Assert.True(await writer.CancelAsync(a.Id, first, default));
        Assert.False(await writer.CancelAsync(a.Id, first.AddMinutes(5), default)); // not Confirmed any more

        await using var check = db.CreateDbContext();
        var stored = await check.Appointments.FindAsync(a.Id);
        Assert.Equal(AppointmentStatus.Cancelled, stored!.Status);
        Assert.Equal(first, stored.CancelledAt);
    }

    [Theory]
    [InlineData(0)]   // start exactly at now: started (start_at <= now)
    [InlineData(15)]  // in progress
    public async Task AC19_Cancel_StartedAppointment_IsRefusedByTheDatabase(int minutesAfterStart)
    {
        var d = await CreateAsync(db);
        var a = d.Appointment(d.BayA, d.TechnicianA, Monday0900);
        var writer = NewWriter();
        await writer.InsertAsync(a, default);

        Assert.False(await writer.CancelAsync(a.Id, Monday0900.AddMinutes(minutesAfterStart), default));

        await using var check = db.CreateDbContext();
        var stored = await check.Appointments.FindAsync(a.Id);
        Assert.Equal(AppointmentStatus.Confirmed, stored!.Status);
        Assert.Null(stored.CancelledAt);
    }

    [Fact]
    public async Task AC14a_NonExclusionDatabaseError_IsNotTranslatedToSlotTaken()
    {
        var d = await CreateAsync(db);
        var orphan = d.Appointment(d.BayA, d.TechnicianA, Monday0900);
        orphan.VehicleId = Guid.NewGuid(); // foreign key violation (23503), not 23P01

        var e = await Assert.ThrowsAsync<DbUpdateException>(() => NewWriter().InsertAsync(orphan, default));

        Assert.IsNotType<SlotTakenException>(e);
    }
}
