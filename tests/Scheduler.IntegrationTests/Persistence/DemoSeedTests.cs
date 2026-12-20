using Npgsql;
using Scheduler.IntegrationTests.Infrastructure;

namespace Scheduler.IntegrationTests.Persistence;

/// <summary>Each test uses its own empty database: the seed only runs when there are no dealerships.</summary>
[Collection(PostgresCollection.Name)]
public class DemoSeedTests(PostgresFixture db)
{
    [Fact]
    public async Task AC8_StartupInDevelopment_SeedsDemoDataThatCanShowAConflict()
    {
        var connectionString = await db.CreateEmptyDatabaseAsync();

        await StartApiAsync(connectionString, "Development");

        await using var connection = await OpenAsync(connectionString);
        Assert.True(await ScalarAsync(connection, "SELECT count(*) FROM dealership") >= 1);
        Assert.True(await ScalarAsync(connection,
            "SELECT max(n) FROM (SELECT count(*) AS n FROM bay GROUP BY dealership_id) b") >= 2);
        Assert.True(await ScalarAsync(connection,
            "SELECT max(n) FROM (SELECT count(DISTINCT t.id) AS n FROM technician t " +
            "JOIN technician_skill ts ON ts.technician_id = t.id GROUP BY t.dealership_id) x") >= 2);
        Assert.True(await ScalarAsync(connection, "SELECT count(*) FROM service_type_vehicle_type") >= 1);
        Assert.True(await ScalarAsync(connection, "SELECT count(*) FROM customer") >= 1);
        Assert.True(await ScalarAsync(connection, "SELECT count(*) FROM vehicle") >= 1);
        Assert.True(await ScalarAsync(connection, "SELECT count(*) FROM appointment") == 0);

        // A service type with exactly one qualified active technician at some dealership:
        // two bookings at the same time for it must conflict.
        Assert.True(await ScalarAsync(connection,
            "SELECT count(*) FROM (SELECT st.id, t.dealership_id FROM service_type st " +
            "JOIN technician_skill ts ON ts.skill_id = st.required_skill_id " +
            "JOIN technician t ON t.id = ts.technician_id AND t.is_active " +
            "GROUP BY st.id, t.dealership_id HAVING count(*) = 1) single") >= 1);
    }

    [Fact]
    public async Task AC8_SecondStartupInDevelopment_AddsNoDuplicateRows()
    {
        var connectionString = await db.CreateEmptyDatabaseAsync();
        await StartApiAsync(connectionString, "Development");
        var before = await CountAllAsync(connectionString);

        await StartApiAsync(connectionString, "Development");

        Assert.Equal(before, await CountAllAsync(connectionString));
    }

    [Fact]
    public async Task AC8_StartupOutsideDevelopment_SeedsNothing()
    {
        var connectionString = await db.CreateEmptyDatabaseAsync();

        await StartApiAsync(connectionString, "Production");

        await using var connection = await OpenAsync(connectionString);
        Assert.Equal(0, await ScalarAsync(connection, "SELECT count(*) FROM dealership"));
    }

    private static async Task StartApiAsync(string connectionString, string environment)
    {
        await using var api = new ApiFactory(connectionString, environment);
        api.CreateClient(); // builds and starts the host, which runs startup
    }

    private static async Task<string> CountAllAsync(string connectionString)
    {
        await using var connection = await OpenAsync(connectionString);
        var counts = new List<string>();
        foreach (var table in new[] { "dealership", "bay", "technician", "skill", "technician_skill", "vehicle_type",
                     "service_type", "service_type_vehicle_type", "customer", "vehicle" })
            counts.Add($"{table}={await ScalarAsync(connection, $"SELECT count(*) FROM {table}")}");
        return string.Join(", ", counts);
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<long> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L);
    }
}
