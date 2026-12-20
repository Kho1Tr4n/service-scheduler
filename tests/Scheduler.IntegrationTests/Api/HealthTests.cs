using System.Net;
using Npgsql;
using Scheduler.IntegrationTests.Infrastructure;
using Testcontainers.PostgreSql;

namespace Scheduler.IntegrationTests.Api;

[Collection(PostgresCollection.Name)]
public class HealthTests(PostgresFixture db)
{
    [Fact]
    public async Task AC9_Health_WhenDatabaseIsReachable_Returns200()
    {
        await using var api = new ApiFactory(db.ConnectionString, "Testing");

        var response = await api.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AC9_Health_WhenDatabaseIsUnreachable_Returns503()
    {
        // A dedicated container, so stopping it does not affect other tests. The API must start
        // (it migrates on startup), so the database is stopped after startup.
        await using var container = new PostgreSqlBuilder("postgres:17").Build();
        await container.StartAsync();
        var connectionString = new NpgsqlConnectionStringBuilder(container.GetConnectionString())
        {
            Timeout = 2, // seconds; keeps the failing health check from hanging the test
        }.ConnectionString;
        await using var api = new ApiFactory(connectionString, "Testing");
        var client = api.CreateClient();
        await container.StopAsync();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }
}
