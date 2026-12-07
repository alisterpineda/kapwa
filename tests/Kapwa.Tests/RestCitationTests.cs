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
    public async Task The_citation_endpoint_returns_the_marriage_citation_with_every_name_and_what_cites_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        (_, User stranger, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadMarriageAsync(client, ct);

        JsonObject fixture = await TestCitations.ReadMarriageFixtureAsync(ct);
        JsonArray fixtureNames = fixture["names"]!.AsArray();

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        HttpResponseMessage response = await web.GetAsync($"/api/citations/{citation.CitationId}", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        JsonElement[] names = body.GetProperty("names").EnumerateArray().ToArray();
        Assert.Equal(9, names.Length);
        Assert.Equal(
            fixtureNames.Select(p => p!["nameAsWritten"]!.GetValue<string>()),
            names.Select(r => r.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal(7, names.Count(n => n.TryGetProperty("person", out JsonElement p) && p.ValueKind == JsonValueKind.Object));
        for (int i = 0; i < names.Length; i++)
        {
            string key = fixtureNames[i]!["ref"]!.GetValue<string>();
            if (citation.Persons.TryGetValue(key, out Guid personId))
            {
                Assert.Equal(personId, names[i].GetProperty("person").GetProperty("personId").GetGuid());
            }
        }

        JsonElement[] cites = body.GetProperty("cites").EnumerateArray().ToArray();
        Assert.Equal(12, cites.Count(c => c.GetProperty("targetType").GetString() == "fact"));
        Assert.Equal(4, cites.Count(c => c.GetProperty("targetType").GetString() == "relationship"));
        Assert.Contains("amonestaciones", body.GetProperty("untrusted").GetProperty("notes").GetString());

        JsonElement marriage = cites.First(c => c.GetProperty("conclusionType").GetString() == "marriage");
        Guid[] spouses = marriage.GetProperty("persons").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()).ToArray();
        Assert.Equivalent(new[] { citation.Persons["groom"], citation.Persons["bride"] }, spouses);

        HttpResponseMessage missing = await web.GetAsync($"/api/citations/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("citation_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        JsonElement fromOther = await WebTestClient.GetOkAsync(other, $"/api/citations/{citation.CitationId}", ct);
        Assert.Equal(citation.CitationId, fromOther.GetProperty("id").GetGuid());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/citations/{citation.CitationId}", ct)).StatusCode);
    }
}