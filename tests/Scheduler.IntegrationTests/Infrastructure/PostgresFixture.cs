using Microsoft.EntityFrameworkCore;
using Npgsql;
using Scheduler.Infrastructure.Persistence;
using Testcontainers.PostgreSql;

namespace Scheduler.IntegrationTests.Infrastructure;

/// <summary>One PostgreSQL container per test collection, migrated once with the real migrations.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public SchedulerDbContext CreateDbContext() =>
        new(SchedulerDbContextOptions.Configure(new DbContextOptionsBuilder<SchedulerDbContext>(), ConnectionString).Options);

    /// <summary>Creates an empty database in the same container and returns its connection string.</summary>
    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var name = "t_" + Guid.NewGuid().ToString("N");
        await using (var connection = await OpenConnectionAsync())
        await using (var command = new NpgsqlCommand($"CREATE DATABASE {name}", connection))
            await command.ExecuteNonQueryAsync();

        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name }.ConnectionString;
    }

    public async Task<NpgsqlConnection> OpenConnectionAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
    public const string Name = "postgres";
}
