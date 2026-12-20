using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Scheduler.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` to build the model; it never connects.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SchedulerDbContext>
{
    public SchedulerDbContext CreateDbContext(string[] args) =>
        new(SchedulerDbContextOptions.Configure(new DbContextOptionsBuilder<SchedulerDbContext>(),
            "Host=localhost;Database=scheduler").Options);
}
