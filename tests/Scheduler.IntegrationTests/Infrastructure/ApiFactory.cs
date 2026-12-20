using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Scheduler.IntegrationTests.Infrastructure;

/// <summary>Starts the real API (Program.cs) against the given database and environment.</summary>
public sealed class ApiFactory(string connectionString, string environment) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:Scheduler", connectionString);
    }
}
