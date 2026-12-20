namespace Scheduler.Domain;

public class Dealership
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Phone { get; set; }

    /// <summary>IANA timezone id, e.g. "Europe/London".</summary>
    public required string Timezone { get; set; }

    public TimeOnly OpeningTime { get; set; }
    public TimeOnly ClosingTime { get; set; }
}

public class Bay
{
    public Guid Id { get; set; }
    public Guid DealershipId { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Technician
{
    public Guid Id { get; set; }
    public Guid DealershipId { get; set; }
    public required string Name { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Skill
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
}

public class TechnicianSkill
{
    public Guid TechnicianId { get; set; }
    public Guid SkillId { get; set; }
}

public class VehicleType
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
}

public class ServiceType
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public int DurationMinutes { get; set; }
    public Guid RequiredSkillId { get; set; }
    public decimal Price { get; set; }
}

public class ServiceTypeVehicleType
{
    public Guid ServiceTypeId { get; set; }
    public Guid VehicleTypeId { get; set; }
}

public class Customer
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}

public class Vehicle
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public Guid VehicleTypeId { get; set; }
    public required string Vin { get; set; }
    public string? Plate { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
}

public enum AppointmentStatus
{
    Confirmed,
    Cancelled,
}

public class Appointment
{
    public Guid Id { get; set; }
    public Guid VehicleId { get; set; }
    public Guid ServiceTypeId { get; set; }
    public Guid BayId { get; set; }
    public Guid TechnicianId { get; set; }

    /// <summary>UTC. The interval is half-open: [StartAt, EndAt).</summary>
    public DateTimeOffset StartAt { get; set; }

    /// <summary>UTC. StartAt + service duration; stored for the exclusion constraints (ADR 0001).</summary>
    public DateTimeOffset EndAt { get; set; }

    /// <summary>Copied from ServiceType.Price at booking time.</summary>
    public decimal Price { get; set; }

    public AppointmentStatus Status { get; set; } = AppointmentStatus.Confirmed;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}
