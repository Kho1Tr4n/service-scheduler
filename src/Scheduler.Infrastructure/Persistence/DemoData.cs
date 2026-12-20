using Scheduler.Domain;

namespace Scheduler.Infrastructure.Persistence;

/// <summary>
/// Demo data for Development only. Fixed ids so demos and .http files can refer to them.
/// Conflict demo: at Northside, "EV battery check" needs the EV skill, which only Tech Ana holds,
/// so two bookings for it at the same time cannot both succeed even though bays are free.
/// </summary>
public static class DemoData
{
    public static class Dealerships
    {
        public static readonly Guid Northside = new("10000000-0000-0000-0000-000000000001");
        public static readonly Guid Riverside = new("10000000-0000-0000-0000-000000000002");
    }

    public static class Skills
    {
        public static readonly Guid General = new("20000000-0000-0000-0000-000000000001");
        public static readonly Guid Diagnostics = new("20000000-0000-0000-0000-000000000002");
        public static readonly Guid EvHighVoltage = new("20000000-0000-0000-0000-000000000003");
    }

    public static class VehicleTypes
    {
        public static readonly Guid Combustion = new("30000000-0000-0000-0000-000000000001");
        public static readonly Guid Electric = new("30000000-0000-0000-0000-000000000002");
    }

    public static class ServiceTypes
    {
        public static readonly Guid OilChange = new("40000000-0000-0000-0000-000000000001");
        public static readonly Guid BrakeInspection = new("40000000-0000-0000-0000-000000000002");
        public static readonly Guid Diagnostics = new("40000000-0000-0000-0000-000000000003");
        public static readonly Guid EvBatteryCheck = new("40000000-0000-0000-0000-000000000004");
    }

    public static class Bays
    {
        public static readonly Guid Northside1 = new("50000000-0000-0000-0000-000000000001");
        public static readonly Guid Northside2 = new("50000000-0000-0000-0000-000000000002");
        public static readonly Guid Northside3Inactive = new("50000000-0000-0000-0000-000000000003");
        public static readonly Guid Riverside1 = new("50000000-0000-0000-0000-000000000004");
        public static readonly Guid Riverside2 = new("50000000-0000-0000-0000-000000000005");
    }

    public static class Technicians
    {
        public static readonly Guid Ana = new("60000000-0000-0000-0000-000000000001");
        public static readonly Guid Ben = new("60000000-0000-0000-0000-000000000002");
        public static readonly Guid Chloe = new("60000000-0000-0000-0000-000000000003");
        public static readonly Guid Dev = new("60000000-0000-0000-0000-000000000004");
        public static readonly Guid Eli = new("60000000-0000-0000-0000-000000000005");
    }

    public static class Customers
    {
        public static readonly Guid One = new("70000000-0000-0000-0000-000000000001");
        public static readonly Guid Two = new("70000000-0000-0000-0000-000000000002");
        public static readonly Guid Three = new("70000000-0000-0000-0000-000000000003");
    }

    public static class Vehicles
    {
        public static readonly Guid CustomerOneHatchback = new("80000000-0000-0000-0000-000000000001");
        public static readonly Guid CustomerOneEv = new("80000000-0000-0000-0000-000000000002");
        public static readonly Guid CustomerTwoEv = new("80000000-0000-0000-0000-000000000003");
        public static readonly Guid CustomerThreeSaloon = new("80000000-0000-0000-0000-000000000004");
    }

    public static void AddTo(SchedulerDbContext db)
    {
        db.Dealerships.AddRange(
            new Dealership { Id = Dealerships.Northside, Name = "Northside Motors (demo)", Phone = "+44 20 0000 0001",
                Timezone = "Europe/London", OpeningTime = new(8, 0), ClosingTime = new(18, 0) },
            new Dealership { Id = Dealerships.Riverside, Name = "Riverside Auto (demo)", Phone = "+49 30 0000 0002",
                Timezone = "Europe/Berlin", OpeningTime = new(7, 30), ClosingTime = new(17, 0) });

        db.Skills.AddRange(
            new Skill { Id = Skills.General, Name = "General maintenance" },
            new Skill { Id = Skills.Diagnostics, Name = "Diagnostics" },
            new Skill { Id = Skills.EvHighVoltage, Name = "EV high voltage", Description = "Certified for high-voltage systems" });

        db.VehicleTypes.AddRange(
            new VehicleType { Id = VehicleTypes.Combustion, Name = "Combustion car" },
            new VehicleType { Id = VehicleTypes.Electric, Name = "Electric car" });

        db.ServiceTypes.AddRange(
            new ServiceType { Id = ServiceTypes.OilChange, Name = "Oil change", DurationMinutes = 60,
                RequiredSkillId = Skills.General, Price = 89.00m },
            new ServiceType { Id = ServiceTypes.BrakeInspection, Name = "Brake inspection", DurationMinutes = 90,
                RequiredSkillId = Skills.General, Price = 120.00m },
            new ServiceType { Id = ServiceTypes.Diagnostics, Name = "Diagnostics", DurationMinutes = 45,
                RequiredSkillId = Skills.Diagnostics, Price = 75.00m },
            new ServiceType { Id = ServiceTypes.EvBatteryCheck, Name = "EV battery check", DurationMinutes = 120,
                RequiredSkillId = Skills.EvHighVoltage, Price = 180.00m });

        db.ServiceTypeVehicleTypes.AddRange(
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.OilChange, VehicleTypeId = VehicleTypes.Combustion },
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.BrakeInspection, VehicleTypeId = VehicleTypes.Combustion },
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.BrakeInspection, VehicleTypeId = VehicleTypes.Electric },
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.Diagnostics, VehicleTypeId = VehicleTypes.Combustion },
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.Diagnostics, VehicleTypeId = VehicleTypes.Electric },
            new ServiceTypeVehicleType { ServiceTypeId = ServiceTypes.EvBatteryCheck, VehicleTypeId = VehicleTypes.Electric });

        db.Bays.AddRange(
            new Bay { Id = Bays.Northside1, DealershipId = Dealerships.Northside, Name = "Bay 1" },
            new Bay { Id = Bays.Northside2, DealershipId = Dealerships.Northside, Name = "Bay 2" },
            new Bay { Id = Bays.Northside3Inactive, DealershipId = Dealerships.Northside, Name = "Bay 3 (closed for repair)", IsActive = false },
            new Bay { Id = Bays.Riverside1, DealershipId = Dealerships.Riverside, Name = "Bay A" },
            new Bay { Id = Bays.Riverside2, DealershipId = Dealerships.Riverside, Name = "Bay B" });

        db.Technicians.AddRange(
            new Technician { Id = Technicians.Ana, DealershipId = Dealerships.Northside, Name = "Ana (demo)" },
            new Technician { Id = Technicians.Ben, DealershipId = Dealerships.Northside, Name = "Ben (demo)" },
            new Technician { Id = Technicians.Chloe, DealershipId = Dealerships.Northside, Name = "Chloe (demo)", IsActive = false },
            new Technician { Id = Technicians.Dev, DealershipId = Dealerships.Riverside, Name = "Dev (demo)" },
            new Technician { Id = Technicians.Eli, DealershipId = Dealerships.Riverside, Name = "Eli (demo)" });

        db.TechnicianSkills.AddRange(
            new TechnicianSkill { TechnicianId = Technicians.Ana, SkillId = Skills.General },
            new TechnicianSkill { TechnicianId = Technicians.Ana, SkillId = Skills.EvHighVoltage },
            new TechnicianSkill { TechnicianId = Technicians.Ben, SkillId = Skills.General },
            new TechnicianSkill { TechnicianId = Technicians.Ben, SkillId = Skills.Diagnostics },
            // Chloe is inactive, so her EV skill does not make her a candidate.
            new TechnicianSkill { TechnicianId = Technicians.Chloe, SkillId = Skills.EvHighVoltage },
            new TechnicianSkill { TechnicianId = Technicians.Dev, SkillId = Skills.General },
            new TechnicianSkill { TechnicianId = Technicians.Dev, SkillId = Skills.Diagnostics },
            new TechnicianSkill { TechnicianId = Technicians.Eli, SkillId = Skills.General });

        db.Customers.AddRange(
            new Customer { Id = Customers.One, Name = "Demo Customer One", Phone = "+44 7000 000001", Email = "one@example.com" },
            new Customer { Id = Customers.Two, Name = "Demo Customer Two", Email = "two@example.com" },
            new Customer { Id = Customers.Three, Name = "Demo Customer Three", Phone = "+49 1500 000003" });

        db.Vehicles.AddRange(
            new Vehicle { Id = Vehicles.CustomerOneHatchback, CustomerId = Customers.One, VehicleTypeId = VehicleTypes.Combustion,
                Vin = "DEMO0000000000001", Plate = "DEMO 001", Make = "Generic", Model = "Hatchback" },
            new Vehicle { Id = Vehicles.CustomerOneEv, CustomerId = Customers.One, VehicleTypeId = VehicleTypes.Electric,
                Vin = "DEMO0000000000002", Plate = "DEMO 002", Make = "Generic", Model = "EV" },
            new Vehicle { Id = Vehicles.CustomerTwoEv, CustomerId = Customers.Two, VehicleTypeId = VehicleTypes.Electric,
                Vin = "DEMO0000000000003", Plate = "DEMO 003", Make = "Generic", Model = "EV" },
            new Vehicle { Id = Vehicles.CustomerThreeSaloon, CustomerId = Customers.Three, VehicleTypeId = VehicleTypes.Combustion,
                Vin = "DEMO0000000000004", Plate = "DEMO 004", Make = "Generic", Model = "Saloon" });
    }
}
