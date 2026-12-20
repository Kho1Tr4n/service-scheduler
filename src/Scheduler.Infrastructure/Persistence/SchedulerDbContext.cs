using Microsoft.EntityFrameworkCore;
using Scheduler.Domain;

namespace Scheduler.Infrastructure.Persistence;

public class SchedulerDbContext(DbContextOptions<SchedulerDbContext> options) : DbContext(options)
{
    public DbSet<Dealership> Dealerships => Set<Dealership>();
    public DbSet<Bay> Bays => Set<Bay>();
    public DbSet<Technician> Technicians => Set<Technician>();
    public DbSet<Skill> Skills => Set<Skill>();
    public DbSet<TechnicianSkill> TechnicianSkills => Set<TechnicianSkill>();
    public DbSet<VehicleType> VehicleTypes => Set<VehicleType>();
    public DbSet<ServiceType> ServiceTypes => Set<ServiceType>();
    public DbSet<ServiceTypeVehicleType> ServiceTypeVehicleTypes => Set<ServiceTypeVehicleType>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasPostgresExtension("btree_gist");

        b.Entity<Dealership>(e => e.ToTable("dealership"));
        b.Entity<Bay>(e =>
        {
            e.ToTable("bay");
            e.HasOne<Dealership>().WithMany().HasForeignKey(x => x.DealershipId);
        });
        b.Entity<Technician>(e =>
        {
            e.ToTable("technician");
            e.HasOne<Dealership>().WithMany().HasForeignKey(x => x.DealershipId);
        });
        b.Entity<Skill>(e => e.ToTable("skill"));
        b.Entity<TechnicianSkill>(e =>
        {
            e.ToTable("technician_skill");
            e.HasKey(x => new { x.TechnicianId, x.SkillId });
            e.HasOne<Technician>().WithMany().HasForeignKey(x => x.TechnicianId);
            e.HasOne<Skill>().WithMany().HasForeignKey(x => x.SkillId);
        });
        b.Entity<VehicleType>(e => e.ToTable("vehicle_type"));
        b.Entity<ServiceType>(e =>
        {
            e.ToTable("service_type");
            e.Property(x => x.Price).HasPrecision(12, 2);
            e.HasOne<Skill>().WithMany().HasForeignKey(x => x.RequiredSkillId);
        });
        b.Entity<ServiceTypeVehicleType>(e =>
        {
            e.ToTable("service_type_vehicle_type");
            e.HasKey(x => new { x.ServiceTypeId, x.VehicleTypeId });
            e.HasOne<ServiceType>().WithMany().HasForeignKey(x => x.ServiceTypeId);
            e.HasOne<VehicleType>().WithMany().HasForeignKey(x => x.VehicleTypeId);
        });
        b.Entity<Customer>(e => e.ToTable("customer"));
        b.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicle");
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
            e.HasOne<VehicleType>().WithMany().HasForeignKey(x => x.VehicleTypeId);
        });
        b.Entity<Appointment>(e =>
        {
            e.ToTable("appointment", t =>
            {
                // The exclusion constraints (ADR 0001) are raw SQL in the migration and compare
                // status with the literal 'Cancelled': keep the enum names and this check in step.
                t.HasCheckConstraint("ck_appointment_status", "status IN ('Confirmed', 'Cancelled')");
                t.HasCheckConstraint("ck_appointment_end_after_start", "end_at > start_at");
            });
            e.Property(x => x.Price).HasPrecision(12, 2);
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId);
            e.HasOne<ServiceType>().WithMany().HasForeignKey(x => x.ServiceTypeId);
            e.HasOne<Bay>().WithMany().HasForeignKey(x => x.BayId);
            e.HasOne<Technician>().WithMany().HasForeignKey(x => x.TechnicianId);
        });

        // History is kept: deleting a referenced row must fail rather than cascade.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }
}
