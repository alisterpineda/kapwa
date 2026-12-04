using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestPersonTests(PostgresFixture postgres)
{
    private static readonly string[] Compared = ["id", "facts", "relationships", "namedIn"];

    [Fact]
    public async Task The_person_endpoint_returns_what_get_person_returns_to_any_signed_in_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadBaptismAsync(client, ct);
        Guid childId = citation.Persons["child"];

        JsonElement viaMcp = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{childId}}}"}""", ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/persons/{childId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        foreach (string property in Compared)
        {
            Assert.Equal(WithoutNulls(viaMcp.GetProperty(property)), WithoutNulls(body.GetProperty(property)));
        }

        Assert.True(body.TryGetProperty("namedIn", out _));
        Assert.False(body.TryGetProperty("entries", out _));

        JsonElement baptism = Assert.Single(body.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "baptism");
        Assert.False(baptism.GetProperty("unsourced").GetBoolean());
        Assert.Contains(baptism.GetProperty("citations").EnumerateArray(), c => c.GetProperty("citationId").GetGuid() == citation.CitationId);

        HttpResponseMessage missing = await web.GetAsync($"/api/persons/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("person_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        JsonElement fromOther = await WebTestClient.GetOkAsync(other, $"/api/persons/{childId}", ct);
        Assert.Equal(childId, fromOther.GetProperty("id").GetGuid());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{childId}", ct)).StatusCode);
    }

    private static string WithoutNulls(JsonElement element) => Strip(JsonNode.Parse(element.GetRawText())).ToJsonString();

    private static JsonNode Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                JsonObject result = [];
                foreach ((string key, JsonNode? value) in obj)
                {
                    if (value is not null)
                    {
                        result[key] = Strip(value);
                    }
                }

                return result;
            case JsonArray array:
                JsonArray items = [];
                foreach (JsonNode? item in array)
                {
                    items.Add(item is null ? null : Strip(item));
                }

                return items;
            default:
                return node!.DeepClone();
        }
    }
}