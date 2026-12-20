using Scheduler.Domain;
using Scheduler.Infrastructure.Persistence;

namespace Scheduler.IntegrationTests.Infrastructure;

/// <summary>
/// A self-contained dealership with two bays and two technicians, created with new ids
/// for each test so tests never share rows and can run in any order.
/// </summary>
public sealed record TestDealership(Guid BayA, Guid BayB, Guid TechnicianA, Guid TechnicianB, Guid VehicleId, Guid ServiceTypeId)
{
    public Guid DealershipId { get; init; }
    public Guid SkillId { get; init; }
    public Guid VehicleTypeId { get; init; }

    public static readonly DateTimeOffset Monday0900 = new(2030, 1, 7, 9, 0, 0, TimeSpan.Zero);

    public static async Task<TestDealership> CreateAsync(PostgresFixture db)
    {
        var dealership = new Dealership
        {
            Id = Guid.NewGuid(), Name = "Test dealership", Timezone = "Europe/London",
            OpeningTime = new TimeOnly(8, 0), ClosingTime = new TimeOnly(18, 0),
        };
        var skill = new Skill { Id = Guid.NewGuid(), Name = "General" };
        var vehicleType = new VehicleType { Id = Guid.NewGuid(), Name = "Car" };
        var serviceType = new ServiceType
        {
            Id = Guid.NewGuid(), Name = "Oil change", DurationMinutes = 60, RequiredSkillId = skill.Id, Price = 89.00m,
        };
        var customer = new Customer { Id = Guid.NewGuid(), Name = "Test customer" };
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(), CustomerId = customer.Id, VehicleTypeId = vehicleType.Id, Vin = "TESTVIN0000000001",
        };
        Bay NewBay(string name) => new() { Id = Guid.NewGuid(), DealershipId = dealership.Id, Name = name };
        Technician NewTechnician(string name) => new() { Id = Guid.NewGuid(), DealershipId = dealership.Id, Name = name };
        Bay bayA = NewBay("Bay A"), bayB = NewBay("Bay B");
        Technician techA = NewTechnician("Tech A"), techB = NewTechnician("Tech B");

        await using var context = db.CreateDbContext();
        context.AddRange(dealership, skill, vehicleType, serviceType, customer, vehicle, bayA, bayB, techA, techB);
        // Both technicians hold the skill and the service applies to the vehicle type, so the dealership is bookable.
        context.AddRange(
            new TechnicianSkill { TechnicianId = techA.Id, SkillId = skill.Id },
            new TechnicianSkill { TechnicianId = techB.Id, SkillId = skill.Id },
            new ServiceTypeVehicleType { ServiceTypeId = serviceType.Id, VehicleTypeId = vehicleType.Id });
        await context.SaveChangesAsync();

        return new TestDealership(bayA.Id, bayB.Id, techA.Id, techB.Id, vehicle.Id, serviceType.Id)
        {
            DealershipId = dealership.Id, SkillId = skill.Id, VehicleTypeId = vehicleType.Id,
        };
    }

    public Appointment Appointment(Guid bayId, Guid technicianId, DateTimeOffset start, int minutes = 60,
        AppointmentStatus status = AppointmentStatus.Confirmed) => new()
    {
        Id = Guid.NewGuid(),
        VehicleId = VehicleId,
        ServiceTypeId = ServiceTypeId,
        BayId = bayId,
        TechnicianId = technicianId,
        StartAt = start,
        EndAt = start.AddMinutes(minutes),
        Price = 89.00m,
        Status = status,
        CreatedAt = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero),
        CancelledAt = status == AppointmentStatus.Cancelled ? new DateTimeOffset(2030, 1, 2, 0, 0, 0, TimeSpan.Zero) : null,
    };
}
