using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Scheduler.IntegrationTests.Infrastructure;

/// <summary>
/// Starts the real API (Program.cs) against the given database and environment.
/// Optionally replaces the clock (tests never read the real time) and adds a log sink.
/// </summary>
public sealed class ApiFactory(string connectionString, string environment, TimeProvider? clock = null, ILoggerProvider? logs = null,
    Action<IServiceCollection>? services = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Scheduler", connectionString);
        if (logs is not null)
            builder.ConfigureLogging(l => l.AddProvider(logs));
        if (clock is not null)
            builder.ConfigureTestServices(s => s.Replace(ServiceDescriptor.Singleton(clock)));
        if (services is not null)
            builder.ConfigureTestServices(services);
    }
}
