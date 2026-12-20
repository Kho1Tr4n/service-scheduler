using Microsoft.EntityFrameworkCore;

namespace Scheduler.Infrastructure.Persistence;

public static class SchedulerDbContextOptions
{
    public static DbContextOptionsBuilder<SchedulerDbContext> Configure(
        DbContextOptionsBuilder<SchedulerDbContext> builder, string connectionString) =>
        builder
            .UseNpgsql(connectionString)
            .UseSnakeCaseNamingConvention();
}
