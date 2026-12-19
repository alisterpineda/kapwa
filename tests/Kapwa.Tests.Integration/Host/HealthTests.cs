using System.Net;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Npgsql;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class HealthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Health_is_ok_and_alive_is_ok_when_the_database_is_reachable()
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        HttpResponseMessage alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Fact]
    public async Task Health_is_unavailable_and_alive_stays_ok_when_the_database_is_gone()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        string databaseName = new NpgsqlConnectionStringBuilder(connectionString).Database!;
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient client = factory.CreateClient();

        // The first request starts the host, which migrates the new database.
        HttpResponseMessage before = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        await using (NpgsqlConnection connection = new(postgres.ConnectionString))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using NpgsqlCommand drop = new($"DROP DATABASE \"{databaseName}\" WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        HttpResponseMessage health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        HttpResponseMessage alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Fact]
    public async Task Health_and_alive_answer_outside_development()
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> production = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        using HttpClient client = production.CreateClient();

        HttpResponseMessage health = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        HttpResponseMessage alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Fact]
    public async Task Healthz_is_gone()
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/healthz", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}