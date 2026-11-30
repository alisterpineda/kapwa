using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Xunit;

namespace Kapwa.Tests;

public class HealthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Healthz_returns_ok_when_the_database_is_reachable()
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/healthz", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }
}