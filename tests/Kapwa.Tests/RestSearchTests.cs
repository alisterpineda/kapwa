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
        (string token, User owner) = await TestTokens.MintAsync(factory);
        (_, User stranger) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid jose = await McpTestClient.CreatePersonAsync(client, "José Alagón", ct);
        Guid josefa = await McpTestClient.CreatePersonAsync(client, "Josefa Ramasola", ct);
        await McpTestClient.CreatePersonAsync(client, "Maria Cruz", ct);

        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement byFirstName = await WebTestClient.GetOkAsync(web, $"/api/search?q=JOSE", ct);
        Assert.Equivalent(new[] { jose, josefa }, Ids(byFirstName));
        Assert.False(byFirstName.GetProperty("truncated").GetBoolean());

        JsonElement bySurname = await WebTestClient.GetOkAsync(web, $"/api/search?q=alagon", ct);
        Assert.Equal([jose], Ids(bySurname));

        JsonElement limited = await WebTestClient.GetOkAsync(web, $"/api/search?q=a&limit=2", ct);
        Assert.Equal(2, Ids(limited).Length);
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, $"/api/search?q=", "invalid_query", ct);
        await AssertBadRequestAsync(web, $"/api/search?q=jose&limit=51", "invalid_value", ct);

        using HttpClient other = await WebTestClient.SignedInAsync(factory, stranger.Id);
        Assert.Equivalent(new[] { jose, josefa }, Ids(await WebTestClient.GetOkAsync(other, "/api/search?q=jose", ct)));

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/search?q=jose", ct)).StatusCode);
    }

    [Fact]
    public async Task The_search_finds_places_and_sources_when_asked_for_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await TestCitations.LoadMarriageAsync(client, ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Maribojoc Santos", ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement persons = await WebTestClient.GetOkAsync(web, "/api/search?q=maribojoc", ct);
        Assert.Equal("person", persons.GetProperty("kind").GetString());
        Assert.Equal([person], Ids(persons));

        JsonElement places = await WebTestClient.GetOkAsync(web, "/api/search?q=maribojoc&kind=place", ct);
        JsonElement place = Assert.Single(places.GetProperty("results").EnumerateArray());
        Assert.Equal("Maribojoc", place.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement sources = await WebTestClient.GetOkAsync(web, "/api/search?q=maribojoc&kind=source", ct);
        JsonElement source = Assert.Single(sources.GetProperty("results").EnumerateArray());
        Assert.Contains("Religious Marriage Records", source.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        await AssertBadRequestAsync(web, "/api/search?q=maribojoc&kind=tree", "invalid_value", ct);
    }

    [Fact]
    public async Task The_search_finds_holding_files_by_name_or_caption_ignoring_case_and_accents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid holdingId = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        HttpResponseMessage image = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?fileName=maribojoc.png", TestMedia.Png(), "image/png", true, ct);
        image.EnsureSuccessStatusCode();
        Guid bautismos = await TestMedia.UploadToHoldingAsync(web, holdingId, "%PDF-1.7 bautismos"u8.ToArray(), "Bautismos Maribójoc 1890.pdf", ct);
        Guid index = await TestMedia.UploadToHoldingAsync(web, holdingId, "index archive"u8.ToArray(), "index.zip", ct, caption: "Libro de entierros, Maribojoc");
        await TestMedia.UploadToHoldingAsync(web, holdingId, "%PDF-1.7 other"u8.ToArray(), "other.pdf", ct, caption: "Tagbilaran");

        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=maribojoc", ct);
        Assert.Equal("file", found.GetProperty("kind").GetString());
        Assert.Equal([bautismos, index], Ids(found));
        foreach (JsonElement hit in found.GetProperty("results").EnumerateArray())
        {
            Assert.Equal("Register", hit.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        }

        Assert.Equal([index], Ids(await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=ENTIERROS", ct)));
        Assert.Empty(Ids(await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=zip%20libro", ct)));

        JsonElement source = (await WebTestClient.GetOkAsync(web, "/api/search?kind=source&q=register", ct)).GetProperty("results")[0];
        Assert.False(source.TryGetProperty("contentType", out _));
        Assert.False(source.GetProperty("untrusted").TryGetProperty("caption", out _));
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