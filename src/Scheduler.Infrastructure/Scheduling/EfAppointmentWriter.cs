using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scheduler.Application.Scheduling;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;

namespace Scheduler.Infrastructure.Scheduling;

/// <summary>
/// Inserts appointments. Each insert uses its own short-lived context, so an entity rejected with 23P01
/// is disposed with its context and never sent again on the next attempt (see Feature 02 plan, Risks).
/// </summary>
public sealed class EfAppointmentWriter(IDbContextFactory<SchedulerDbContext> factory) : IAppointmentWriter
{
    public async Task InsertAsync(Appointment appointment, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } pg)
        {
            // ADR 0001: another booking holds this bay or technician. Only this error becomes a retry.
            throw new SlotTakenException(pg.ConstraintName, e);
        }
    }
}
