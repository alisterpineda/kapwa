using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestSearchTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Search_finds_persons_by_name_ignoring_case_and_accents_and_refuses_a_blank_query()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid jose = await McpTestClient.CreatePersonAsync(client, treeId, "José Alagón", ct);
        Guid josefa = await McpTestClient.CreatePersonAsync(client, treeId, "Josefa Ramasola", ct);
        await McpTestClient.CreatePersonAsync(client, treeId, "Maria Cruz", ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement byFirstName = await GetOkAsync(web, $"/api/trees/{treeId}/search?q=JOSE", ct);
        Assert.Equivalent(new[] { jose, josefa }, Ids(byFirstName));
        Assert.False(byFirstName.GetProperty("truncated").GetBoolean());

        JsonElement bySurname = await GetOkAsync(web, $"/api/trees/{treeId}/search?q=alagon", ct);
        Assert.Equal([jose], Ids(bySurname));

        JsonElement limited = await GetOkAsync(web, $"/api/trees/{treeId}/search?q=a&limit=2", ct);
        Assert.Equal(2, Ids(limited).Length);
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, $"/api/trees/{treeId}/search?q=", "invalid_query", ct);
        await AssertBadRequestAsync(web, $"/api/trees/{treeId}/search?q=jose&limit=51", "invalid_value", ct);

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/trees/{treeId}/search?q=jose", ct)).StatusCode);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/trees/{treeId}/search?q=jose", ct)).StatusCode);
    }

    private static async Task<JsonElement> GetOkAsync(HttpClient web, string url, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    private static async Task AssertBadRequestAsync(HttpClient web, string url, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    private static Guid[] Ids(JsonElement result) =>
        result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();
}