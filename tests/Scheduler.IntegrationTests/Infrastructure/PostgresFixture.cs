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
