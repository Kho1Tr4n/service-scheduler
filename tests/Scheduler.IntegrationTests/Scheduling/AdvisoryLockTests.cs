using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Scheduler.Application.Scheduling;
using Scheduler.Infrastructure.Persistence;
using Scheduler.Infrastructure.Scheduling;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Infrastructure.TestDealership;

namespace Scheduler.IntegrationTests.Scheduling;

/// <summary>
/// ADR 0002 / AC-27: each insert takes advisory locks (bay, then technician) in its own transaction.
/// Bookings on different resources never wait; bookings sharing a bay or technician queue and the
/// later one gets a clean 23P01 instead of a deadlock.
/// </summary>
[Collection(PostgresCollection.Name)]
public class AdvisoryLockTests(PostgresFixture db)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    private EfAppointmentWriter NewWriter() => new(new FixtureContextFactory(db));

    /// <summary>A booking in progress: locks taken and row inserted, transaction still open.</summary>
    private async Task<(SchedulerDbContext Ctx, IDbContextTransaction Tx)> BookingInProgressAsync(TestDealership d, Guid bay, Guid tech)
    {
        var ctx = db.CreateDbContext();
        var tx = await ctx.Database.BeginTransactionAsync();
        await ctx.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AdvisoryLockKeys.BayNamespace}, {AdvisoryLockKeys.Fold(bay)})");
        await ctx.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AdvisoryLockKeys.TechnicianNamespace}, {AdvisoryLockKeys.Fold(tech)})");
        ctx.Appointments.Add(d.Appointment(bay, tech, Monday0900));
        await ctx.SaveChangesAsync();
        return (ctx, tx);
    }

    /// <summary>Polls pg_locks (no sleep-and-hope) until some session waits for an advisory lock.</summary>
    private async Task<bool> SomeoneWaitsForAdvisoryLockAsync()
    {
        var deadline = DateTime.UtcNow + Limit;
        await using var connection = await db.OpenConnectionAsync();
        while (DateTime.UtcNow < deadline)
        {
            await using var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted", connection);
            if ((long)(await cmd.ExecuteScalarAsync())! > 0) return true;
            await Task.Delay(20);
        }
        return false;
    }

    [Fact]
    public async Task AC27_DifferentBayAndDifferentTechnician_InsertDoesNotWaitForBookingInProgress()
    {
        var d = await CreateAsync(db);
        var (ctx, tx) = await BookingInProgressAsync(d, d.BayA, d.TechnicianA);
        try
        {
            var other = d.Appointment(d.BayB, d.TechnicianB, Monday0900);

            await NewWriter().InsertAsync(other, default).WaitAsync(Limit); // TimeoutException here would mean it waited

            await using var check = db.CreateDbContext();
            Assert.True(await check.Appointments.AnyAsync(a => a.Id == other.Id));
        }
        finally
        {
            await tx.RollbackAsync();
            await ctx.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("bay")]
    [InlineData("technician")]
    public async Task AC27_SharedResource_InsertWaitsForBookingInProgress_ThenGets23P01(string shared)
    {
        var d = await CreateAsync(db);
        var (ctx, tx) = await BookingInProgressAsync(d, d.BayA, d.TechnicianA);
        var contender = shared == "bay"
            ? d.Appointment(d.BayA, d.TechnicianB, Monday0900)
            : d.Appointment(d.BayB, d.TechnicianA, Monday0900);

        var insert = NewWriter().InsertAsync(contender, default);
        Assert.True(await SomeoneWaitsForAdvisoryLockAsync(), "The contending insert never waited for an advisory lock.");
        Assert.False(insert.IsCompleted);

        await tx.CommitAsync();
        await ctx.DisposeAsync();

        var e = await Assert.ThrowsAsync<SlotTakenException>(() => insert.WaitAsync(Limit));
        Assert.Equal(shared == "bay" ? ExclusionConstraints.Bay : ExclusionConstraints.Technician, e.ConstraintName);
    }

    [Fact]
    public async Task AC27_BayAndTechnicianWithTheSameGuid_DoNotShareALock()
    {
        var id = Guid.NewGuid();
        await using var holder = await db.OpenConnectionAsync();
        await using var holding = await holder.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand($"SELECT pg_advisory_xact_lock({AdvisoryLockKeys.BayNamespace}, {AdvisoryLockKeys.Fold(id)})", holder))
            await take.ExecuteNonQueryAsync();

        await using var other = await db.OpenConnectionAsync();
        await using var tryTech = new NpgsqlCommand($"SELECT pg_try_advisory_lock({AdvisoryLockKeys.TechnicianNamespace}, {AdvisoryLockKeys.Fold(id)})", other);
        await using var tryBay = new NpgsqlCommand($"SELECT pg_try_advisory_lock({AdvisoryLockKeys.BayNamespace}, {AdvisoryLockKeys.Fold(id)})", other);

        Assert.True((bool)(await tryTech.ExecuteScalarAsync())!);
        Assert.False((bool)(await tryBay.ExecuteScalarAsync())!);
    }

    [Fact]
    public void AC27_Fold_IsStableAcrossProcessesAndVersions()
    {
        // Pinned value: API instances must agree on keys, so the fold must not depend on runtime hashing.
        Assert.Equal(0x01020304 ^ 0x05060708 ^ 0x090A0B0C ^ 0x0D0E0F10,
            AdvisoryLockKeys.Fold(new Guid("04030201-0605-0807-090a-0b0c0d0e0f10")));
    }
}
