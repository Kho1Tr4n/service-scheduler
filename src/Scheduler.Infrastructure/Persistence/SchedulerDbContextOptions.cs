using Microsoft.EntityFrameworkCore;

namespace Scheduler.Infrastructure.Persistence;

public static class SchedulerDbContextOptions
{
    /// <summary>The one place that configures the provider, so the API, `dotnet ef` and tests build the same model.</summary>
    public static TBuilder Configure<TBuilder>(TBuilder builder, string connectionString)
        where TBuilder : DbContextOptionsBuilder
    {
        builder.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
        return builder;
    }
}
