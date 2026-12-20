namespace Scheduler.Application.Scheduling;

/// <summary>The database rejected an insert because the bay or technician is already booked (SQLSTATE 23P01).</summary>
public sealed class SlotTakenException(string? constraintName, Exception? inner = null)
    : Exception($"Slot taken (constraint: {constraintName ?? "unknown"}).", inner)
{
    public string? ConstraintName { get; } = constraintName;
}
