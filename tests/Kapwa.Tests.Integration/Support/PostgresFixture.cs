using Kapwa.Core;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Testcontainers.PostgreSql;

using Xunit;

[assembly: AssemblyFixture(typeof(Kapwa.Tests.Integration.Support.PostgresFixture))]

namespace Kapwa.Tests.Integration.Support;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        await MigrateAsync(new TestDatabase(ConnectionString));
    }

    public KapwaDbContext CreateDbContext() => new TestDatabase(ConnectionString).CreateDbContext();

    public async Task<string> CreateEmptyDatabaseAsync()
    {
        string name = $"kapwa_{Guid.NewGuid():N}";
        await using NpgsqlConnection connection = new(ConnectionString);
        await connection.OpenAsync();
        await using NpgsqlCommand create = new($"CREATE DATABASE {name}", connection);
        await create.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name, Pooling = false }.ConnectionString;
    }

    public async Task<TestDatabase> CreateMigratedDatabaseAsync()
    {
        TestDatabase database = new(await CreateEmptyDatabaseAsync());
        await MigrateAsync(database);
        return database;
    }

    private static async Task MigrateAsync(TestDatabase database)
    {
        await using KapwaDbContext db = database.CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}