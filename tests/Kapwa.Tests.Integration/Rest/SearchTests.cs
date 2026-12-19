using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class SearchTests(PostgresFixture postgres)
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
    public async Task The_search_finds_source_files_by_name_or_original_file_name_ignoring_case_and_accents()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid sourceId = citation.GetProperty("source").GetProperty("id").GetGuid();
        Guid holdingId = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray()).GetProperty("id").GetGuid();

        HttpResponseMessage image = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?fileName=maribojoc.png", TestImages.Png(), "image/png", true, ct);
        image.EnsureSuccessStatusCode();
        Guid bautismos = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "%PDF-1.7 bautismos"u8.ToArray(), "Bautismos Maribójoc 1890.pdf", ct);
        Guid index = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "index archive"u8.ToArray(), "index.zip", ct, name: "Libro de entierros, Maribojoc");
        await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "%PDF-1.7 other"u8.ToArray(), "other.pdf", ct, name: "Tagbilaran");

        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=maribojoc", ct);
        Assert.Equal("file", found.GetProperty("kind").GetString());
        Assert.Equal([bautismos, index], Ids(found));
        foreach (JsonElement hit in found.GetProperty("results").EnumerateArray())
        {
            Assert.Equal("Register", hit.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        }

        Assert.Equal([index], Ids(await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=ENTIERROS", ct)));
        Assert.Equal([index], Ids(await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=index.zip", ct)));
        Assert.Empty(Ids(await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=maribojoc%20index", ct)));

        JsonElement source = (await WebTestClient.GetOkAsync(web, "/api/search?kind=source&q=register", ct)).GetProperty("results")[0];
        Assert.False(source.TryGetProperty("contentType", out _));
        Assert.False(source.GetProperty("untrusted").TryGetProperty("originalFileName", out _));
    }

    [Fact]
    public async Task The_file_search_gives_each_file_s_repositories()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        (Guid sourceId, Guid[] holdings) = await MediaTests.CreateSourceAsync(web, ["Zeta Archive", "Alpha Library"], ct);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Guid[] repositoryIds = page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("repositoryId").GetGuid()).ToArray();

        Guid both = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 both"u8.ToArray(), "a both.pdf", ct);
        (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{both}", new { name = (string?)null, holdingIds = holdings }, ct)).EnsureSuccessStatusCode();
        Guid none = await TestMedia.UploadToSourceAsync(web, sourceId, null, "%PDF-1.7 none"u8.ToArray(), "b none.pdf", ct);
        Guid alpha = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[1], "%PDF-1.7 alpha"u8.ToArray(), "c alpha.pdf", ct);

        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=file&q=pdf", ct);
        Assert.Equal([both, none, alpha], Ids(found));
        JsonElement[] hits = found.GetProperty("results").EnumerateArray().ToArray();
        Assert.Equal([[repositoryIds[1], repositoryIds[0]], [], [repositoryIds[1]]], hits.Select(h => h.GetProperty("repositoryIds").EnumerateArray().Select(r => r.GetGuid()).ToArray()));
        Assert.Equal([["Alpha Library", "Zeta Archive"], [], ["Alpha Library"]], hits.Select(h => h.GetProperty("untrusted").GetProperty("repositoryNames").EnumerateArray().Select(r => r.GetString()!).ToArray()));
    }

    [Fact]
    public async Task The_search_of_every_kind_answers_each_kind_in_its_own_group()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        Guid citationId = await TestMedia.LoadCitationAsync(client, ct);
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid sourceId = citation.GetProperty("source").GetProperty("id").GetGuid();
        JsonElement holding = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray());
        Guid holdingId = holding.GetProperty("id").GetGuid();
        Guid repositoryId = holding.GetProperty("repositoryId").GetGuid();
        Guid file = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "%PDF-1.7 scan"u8.ToArray(), "Register scan.pdf", ct);
        Guid regina = await McpTestClient.CreatePlaceAsync(client, "Regina", null, ct);
        await McpTestClient.CreatePlaceAsync(client, "Tagbilaran", null, ct);
        Guid reginaCruz = await McpTestClient.CreatePersonAsync(client, "Regina Cruz", ct);
        Guid reginaldo = await McpTestClient.CreatePersonAsync(client, "Reginaldo Sy", ct);
        await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/search/all?q=REGI", ct);
        Assert.Equivalent(new[] { reginaCruz, reginaldo }, Ids(all.GetProperty("persons")), strict: true);
        Assert.Equal([regina], Ids(all.GetProperty("places")));
        Assert.Equal([sourceId], Ids(all.GetProperty("sources")));
        Assert.Equal([repositoryId], Ids(all.GetProperty("repositories")));
        Assert.Equal([file], Ids(all.GetProperty("files")));
        Assert.Equal([citationId], all.GetProperty("citations").GetProperty("results").EnumerateArray().Select(c => c.GetProperty("citationId").GetGuid()).ToArray());
        foreach (string group in new[] { "persons", "citations", "places", "sources", "repositories", "files" })
        {
            Assert.False(all.GetProperty(group).GetProperty("truncated").GetBoolean());
        }

        JsonElement one = await WebTestClient.GetOkAsync(web, "/api/search/all?q=regi&limit=1", ct);
        Assert.Single(one.GetProperty("persons").GetProperty("results").EnumerateArray());
        Assert.True(one.GetProperty("persons").GetProperty("truncated").GetBoolean());
        foreach (string group in new[] { "citations", "places", "sources", "repositories", "files" })
        {
            Assert.False(one.GetProperty(group).GetProperty("truncated").GetBoolean());
        }

        await AssertBadRequestAsync(web, "/api/search/all?q=", "invalid_query", ct);
        await AssertBadRequestAsync(web, "/api/search/all?q=regi&limit=51", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/search/all?q=regi", ct)).StatusCode);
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