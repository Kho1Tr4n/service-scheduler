using Scheduler.Domain;
using Scheduler.Infrastructure.Scheduling;
using Scheduler.IntegrationTests.Infrastructure;
using static Scheduler.IntegrationTests.Infrastructure.TestDealership;

namespace Scheduler.IntegrationTests.Scheduling;

/// <summary>The read store's filters against real PostgreSQL (the booking service relies on them).</summary>
[Collection(PostgresCollection.Name)]
public class EfSchedulingReadStoreTests(PostgresFixture db)
{
    [Fact]
    public async Task AC10_AC12_ActiveBays_OnlyActiveAndOnlyThisDealership()
    {
        var d = await CreateAsync(db);
        var other = await CreateAsync(db);
        await using (var ctx = db.CreateDbContext())
        {
            (await ctx.Bays.FindAsync(d.BayB))!.IsActive = false;
            await ctx.SaveChangesAsync();
        }
        await using var read = db.CreateDbContext();

        var bays = await new EfSchedulingReadStore(read).GetActiveBaysAsync(d.DealershipId, default);

        Assert.Equal(d.BayA, Assert.Single(bays).Id);
        Assert.DoesNotContain(bays, b => b.Id == other.BayA);
    }

    [Fact]
    public async Task AC10_AC12_Technicians_OnlyActiveSkilledAndOnlyThisDealership()
    {
        var d = await CreateAsync(db);
        await CreateAsync(db);
        await using (var ctx = db.CreateDbContext())
        {
            (await ctx.Technicians.FindAsync(d.TechnicianB))!.IsActive = false;
            await ctx.SaveChangesAsync();
        }
        await using var read = db.CreateDbContext();
        var store = new EfSchedulingReadStore(read);

        var skilled = await store.GetActiveTechniciansWithSkillAsync(d.DealershipId, d.SkillId, default);
        var unknownSkill = await store.GetActiveTechniciansWithSkillAsync(d.DealershipId, Guid.NewGuid(), default);

        var t = Assert.Single(skilled);
        Assert.Equal(d.TechnicianA, t.Technician.Id);
        Assert.Contains(d.SkillId, t.SkillIds);
        Assert.Empty(unknownSkill);
    }

    [Fact]
    public async Task AC13_ActiveAppointments_HalfOpenOverlapAndCancelledExcluded()
    {
        var d = await CreateAsync(db);
        var overlapping = d.Appointment(d.BayA, d.TechnicianA, Monday0900);                          // [09:00,10:00)
        var backToBack = d.Appointment(d.BayB, d.TechnicianB, Monday0900.AddHours(1));               // [10:00,11:00)
        var cancelled = d.Appointment(d.BayB, d.TechnicianB, Monday0900, status: AppointmentStatus.Cancelled);
        await using (var ctx = db.CreateDbContext())
        {
            ctx.AddRange(overlapping, backToBack, cancelled);
            await ctx.SaveChangesAsync();
        }
        await using var read = db.CreateDbContext();

        var found = await new EfSchedulingReadStore(read).GetActiveAppointmentsAsync(
            [d.BayA, d.BayB], [d.TechnicianA, d.TechnicianB], Monday0900.AddMinutes(30), Monday0900.AddHours(1), default);

        Assert.Equal(overlapping.Id, Assert.Single(found).Id);
    }
}
