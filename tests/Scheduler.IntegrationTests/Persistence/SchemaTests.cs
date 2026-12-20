using Npgsql;
using Scheduler.IntegrationTests.Infrastructure;

namespace Scheduler.IntegrationTests.Persistence;

[Collection(PostgresCollection.Name)]
public class SchemaTests(PostgresFixture db)
{
    // docs/system-design.md §5
    public static TheoryData<string, string[]> ExpectedTables => new()
    {
        { "dealership", ["id", "name", "phone", "timezone", "opening_time", "closing_time"] },
        { "bay", ["id", "dealership_id", "name", "is_active"] },
        { "technician", ["id", "dealership_id", "name", "phone", "is_active"] },
        { "skill", ["id", "name", "description"] },
        { "technician_skill", ["technician_id", "skill_id"] },
        { "vehicle_type", ["id", "name", "description"] },
        { "service_type", ["id", "name", "description", "duration_minutes", "required_skill_id", "price"] },
        { "service_type_vehicle_type", ["service_type_id", "vehicle_type_id"] },
        { "customer", ["id", "name", "phone", "email"] },
        { "vehicle", ["id", "customer_id", "vehicle_type_id", "vin", "plate", "make", "model"] },
        { "appointment", ["id", "vehicle_id", "service_type_id", "bay_id", "technician_id", "start_at", "end_at",
                          "price", "status", "created_at", "cancelled_at"] },
    };

    [Theory]
    [MemberData(nameof(ExpectedTables))]
    public async Task AC2_Migration_CreatesTableWithExactlyTheDesignedColumns(string table, string[] columns)
    {
        await using var connection = await db.OpenConnectionAsync();

        var actual = await QueryStringsAsync(connection,
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @p",
            table);

        Assert.Equal(columns.Order(), actual.Order());
    }

    [Fact]
    public async Task AC2_Migration_CreatesNoTablesBeyondTheDesign()
    {
        await using var connection = await db.OpenConnectionAsync();

        var actual = await QueryStringsAsync(connection,
            "SELECT table_name FROM information_schema.tables " +
            "WHERE table_schema = 'public' AND table_type = 'BASE TABLE' AND table_name <> '__EFMigrationsHistory'");

        Assert.Equal(ExpectedTables.Select(row => (string)row[0]).Order(), actual.Order());
    }

    [Fact]
    public async Task AC2_Migration_UsesUtcTimestampsAndExactPrices()
    {
        await using var connection = await db.OpenConnectionAsync();

        var types = await QueryStringsAsync(connection,
            "SELECT table_name || '.' || column_name || ':' || data_type || COALESCE('(' || numeric_precision || ',' || numeric_scale || ')', '') " +
            "FROM information_schema.columns WHERE table_schema = 'public' " +
            "AND column_name IN ('start_at', 'end_at', 'created_at', 'cancelled_at', 'price')");

        Assert.Equal(
            new[]
            {
                "appointment.cancelled_at:timestamp with time zone",
                "appointment.created_at:timestamp with time zone",
                "appointment.end_at:timestamp with time zone",
                "appointment.price:numeric(12,2)",
                "appointment.start_at:timestamp with time zone",
                "service_type.price:numeric(12,2)",
            },
            types.Order());
    }

    [Fact]
    public async Task AC2_Migration_EnablesBtreeGist()
    {
        await using var connection = await db.OpenConnectionAsync();

        var extensions = await QueryStringsAsync(connection, "SELECT extname FROM pg_extension");

        Assert.Contains("btree_gist", extensions);
    }

    [Fact(Skip = "Exclusion constraints are added in T3")]
    public async Task AC2_Migration_CreatesBothExclusionConstraintsOnAppointment()
    {
        await using var connection = await db.OpenConnectionAsync();

        var constraints = await QueryStringsAsync(connection,
            "SELECT conname FROM pg_constraint WHERE conrelid = 'appointment'::regclass AND contype = 'x'");

        Assert.Equal(new[] { "no_bay_overlap", "no_technician_overlap" }, constraints.Order());
    }

    private static async Task<List<string>> QueryStringsAsync(NpgsqlConnection connection, string sql, string? parameter = null)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        if (parameter is not null)
            command.Parameters.AddWithValue("p", parameter);

        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetString(0));
        return result;
    }
}
