using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestPlaceTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_place_is_created_renamed_and_moved_and_cannot_be_put_under_itself()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Task<JsonElement> PlaceAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/places/{id}", ct);
        async Task<Guid> CreateAsync(string name, Guid? parent = null)
        {
            HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/places", new { name, parentPlaceId = parent });
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            return (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        static string[] Names(JsonElement list) => list.EnumerateArray().Select(p => p.GetProperty("untrusted").GetProperty("name").GetString()!).ToArray();
        async Task<string[]> SearchAsync(string q) =>
            (await WebTestClient.GetOkAsync(web, $"/api/search?kind=place&q={q}", ct)).GetProperty("results").EnumerateArray()
                .Select(h => h.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!).ToArray();

        Guid bohol = await CreateAsync("Bohol");
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);

        JsonElement jandigPage = await PlaceAsync(jandig);
        Assert.Equal("Jandig", jandigPage.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Maribojoc", "Bohol"], Names(jandigPage.GetProperty("ancestors")));
        Assert.Empty(jandigPage.GetProperty("children").EnumerateArray());
        Assert.Equal(0, jandigPage.GetProperty("factCount").GetInt32());

        JsonElement boholPage = await PlaceAsync(bohol);
        Assert.Empty(boholPage.GetProperty("ancestors").EnumerateArray());
        Assert.Equal(["Maribojoc"], Names(boholPage.GetProperty("children")));

        // A rename reads back and is the name the search finds.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{maribojoc}", new { name = "Loon", parentPlaceId = bohol })).StatusCode);
        Assert.Equal("Loon", (await PlaceAsync(maribojoc)).GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal(["Loon"], await SearchAsync("loon"));
        Assert.Empty(await SearchAsync("maribojoc"));

        // A move under another parent.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{jandig}", new { name = "Jandig", parentPlaceId = bohol })).StatusCode);
        Assert.Equal(["Jandig", "Loon"], Names((await PlaceAsync(bohol)).GetProperty("children")));
        Assert.Empty((await PlaceAsync(maribojoc)).GetProperty("children").EnumerateArray());

        // A place cannot sit under a place below it, or under itself, and keeps no parent.
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/places/{jandig}", new { name = "Jandig", parentPlaceId = maribojoc })).StatusCode);
        foreach (Guid parent in new[] { jandig, bohol })
        {
            HttpResponseMessage refused = await SendAsync(HttpMethod.Put, $"/api/places/{bohol}", new { name = "Bohol", parentPlaceId = parent });
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_parent", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Assert.Empty((await PlaceAsync(bohol)).GetProperty("ancestors").EnumerateArray());

        // A place a fact uses reports the fact.
        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""
            {"kind": "fact", "fact": {"type": "residence", "placeId": "{{{bohol}}}", "participants": [{"personId": "{{{person}}}", "role": "subject"}]}}
            """,
            ct);
        Assert.Equal(1, (await PlaceAsync(bohol)).GetProperty("factCount").GetInt32());

        // An unknown place.
        HttpResponseMessage missing = await web.GetAsync($"/api/places/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("place_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}
