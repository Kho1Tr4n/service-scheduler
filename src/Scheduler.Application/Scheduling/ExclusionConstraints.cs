namespace Scheduler.Application.Scheduling;

/// <summary>
/// Names of the exclusion constraints from ADR 0001, as reported in <see cref="SlotTakenException.ConstraintName"/>.
/// They must match the migration; the integration tests assert both names.
/// </summary>
public static class ExclusionConstraints
{
    public const string Bay = "no_bay_overlap";
    public const string Technician = "no_technician_overlap";
}
