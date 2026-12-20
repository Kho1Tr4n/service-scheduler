using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Scheduler.Application.Scheduling.Ports;
using Scheduler.Infrastructure.Persistence;
using Scheduler.Infrastructure.Scheduling;

namespace Scheduler.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Scheduler";

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Set by the environment (ConnectionStrings__Scheduler), never in appsettings.json.
        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"Connection string '{ConnectionStringName}' is not set. Set the ConnectionStrings__{ConnectionStringName} environment variable.");

        services.AddDbContext<SchedulerDbContext>(options =>
            SchedulerDbContextOptions.Configure(options, connectionString));
        // The writer needs a fresh context per insert (see EfAppointmentWriter); scoped so it shares the options.
        services.AddDbContextFactory<SchedulerDbContext>(options =>
            SchedulerDbContextOptions.Configure(options, connectionString), ServiceLifetime.Scoped);

        services.AddScoped<ISchedulingReadStore, EfSchedulingReadStore>();
        services.AddScoped<IAppointmentWriter, EfAppointmentWriter>();

        return services;
    }
}
