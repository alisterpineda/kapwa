using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestCitationTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_citation_endpoint_returns_the_marriage_entry_with_every_record_person_and_claim()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        LoadedEntry entry = await TestEntries.LoadMarriageAsync(client, treeId, ct);

        JsonObject fixture = await TestEntries.ReadMarriageFixtureAsync(ct);
        JsonArray fixturePersons = fixture["recordPersons"]!.AsArray();
        JsonArray fixtureClaims = fixture["claims"]!.AsArray();

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/trees/{treeId}/citations/{entry.CitationId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        JsonElement[] recordPersons = body.GetProperty("recordPersons").EnumerateArray().ToArray();
        Assert.Equal(9, recordPersons.Length);
        Assert.Equal(
            fixturePersons.Select(p => p!["nameAsWritten"]!.GetValue<string>()),
            recordPersons.Select(r => r.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        for (int i = 0; i < recordPersons.Length; i++)
        {
            string key = fixturePersons[i]!["ref"]!.GetValue<string>();
            JsonElement link = Assert.Single(recordPersons[i].GetProperty("links").EnumerateArray());
            Assert.Equal("asserted", link.GetProperty("status").GetString());
            Assert.Equal(entry.Persons[key], link.GetProperty("personId").GetGuid());
        }

        JsonElement[] claims = body.GetProperty("claims").EnumerateArray().ToArray();
        Assert.Equal(14, claims.Length);
        Assert.Equal(
            fixtureClaims.Select(c => c!["type"]!.GetValue<string>()),
            claims.Select(c => c.GetProperty("type").GetString()));

        JsonElement marriage = claims[0];
        JsonElement support = Assert.Single(marriage.GetProperty("supports").EnumerateArray());
        Guid[] supported = support.GetProperty("persons").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()).ToArray();
        Assert.Equivalent(new[] { entry.Persons["groom"], entry.Persons["bride"] }, supported);

        HttpResponseMessage missing = await web.GetAsync($"/api/trees/{treeId}/citations/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("citation_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/trees/{treeId}/citations/{entry.CitationId}", ct)).StatusCode);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/trees/{treeId}/citations/{entry.CitationId}", ct)).StatusCode);
    }
}