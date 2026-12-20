using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scheduler.Application.Scheduling;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;

namespace Scheduler.Infrastructure.Scheduling;

/// <summary>
/// Inserts appointments. Each insert uses its own short-lived context, so an entity rejected with 23P01
/// is disposed with its context and never sent again on the next attempt (Feature 02 plan, Risks).
/// Each insert runs in its own transaction and first takes advisory locks on the bay, then the technician
/// (ADR 0002), so conflicting inserts queue instead of deadlocking inside the exclusion-constraint check.
/// The exclusion constraints (ADR 0001) remain the guarantee.
/// </summary>
public sealed class EfAppointmentWriter(IDbContextFactory<SchedulerDbContext> factory) : IAppointmentWriter
{
    public async Task InsertAsync(Appointment appointment, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); // locks end with it (commit or rollback)

        // Fixed order: bay first, technician second. Separate namespaces: a bay and a technician never share a lock.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({AdvisoryLockKeys.BayNamespace}, {AdvisoryLockKeys.Fold(appointment.BayId)})", ct);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({AdvisoryLockKeys.TechnicianNamespace}, {AdvisoryLockKeys.Fold(appointment.TechnicianId)})", ct);

        db.Appointments.Add(appointment);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } pg)
        {
            // ADR 0001: another booking holds this bay or technician. Only this error becomes a retry;
            // anything else (including a 40P01 deadlock, which ADR 0002 should prevent) propagates as a 500.
            throw new SlotTakenException(pg.ConstraintName, e);
        }
    }

    /// <summary>
    /// One conditional UPDATE. "status = Confirmed" makes a concurrent second cancel change nothing (the first
    /// cancelled_at is kept). "start_at > now" is defense in depth: the writer refuses a started appointment even
    /// if a caller skips the service check or a future change moves start_at. No advisory locks: cancelling only
    /// frees a slot (ADR 0002).
    /// </summary>
    public async Task<bool> CancelAsync(Guid appointmentId, DateTimeOffset cancelledAt, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var changed = await db.Appointments
            .Where(a => a.Id == appointmentId && a.Status == AppointmentStatus.Confirmed && a.StartAt > cancelledAt)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, AppointmentStatus.Cancelled)
                .SetProperty(a => a.CancelledAt, cancelledAt), ct);
        return changed == 1;
    }
}
