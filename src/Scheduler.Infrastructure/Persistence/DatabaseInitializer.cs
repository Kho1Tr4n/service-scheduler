using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Scheduler.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    /// <summary>
    /// Applies pending migrations, then seeds demo data if requested and the database has no dealerships.
    /// Runs once at startup. With several API instances, migrations should run as a separate deployment step instead.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, bool seedDemoData, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SchedulerDbContext>();

        await db.Database.MigrateAsync(ct);

        if (seedDemoData && !await db.Dealerships.AnyAsync(ct))
        {
            DemoData.AddTo(db);
            await db.SaveChangesAsync(ct);
        }
    }
}
