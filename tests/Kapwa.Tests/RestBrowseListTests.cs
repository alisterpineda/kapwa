using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestBrowseListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_citation_list_is_newest_first_and_a_query_matches_the_source_title_or_a_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/citations", ct);
        Assert.Equal([marriage.CitationId, baptism.CitationId], CitationIds(all));
        Assert.False(all.GetProperty("truncated").GetBoolean());
        JsonElement first = all.GetProperty("results")[0];
        Assert.Contains("Religious Marriage Records", first.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        Assert.Equal("f. 153, no. 85", first.GetProperty("untrusted").GetProperty("locator").GetString());
        string?[] names = first.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()).ToArray();
        Assert.Equal(4, names.Length);
        Assert.Contains("Antonio Alagon", names);

        // Eleuterio is named in the baptism citation only, and only the marriage's source has "marriage" in its title.
        Assert.Equal([baptism.CitationId], CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations?q=ELEUTERIO", ct)));
        Assert.Equal([marriage.CitationId], CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations?q=marriage%20records", ct)));
        Assert.Empty(CitationIds(await WebTestClient.GetOkAsync(web, "/api/citations?q=nobody%20by%20this%20name", ct)));

        // A person narrows the list to the citations with a name linked to them, and each row lists the persons its names stand for.
        Guid named = baptism.Persons.Values.First(p => !marriage.Persons.Values.Contains(p));
        JsonElement naming = await WebTestClient.GetOkAsync(web, $"/api/citations?personId={named}", ct);
        Assert.Equal([baptism.CitationId], CitationIds(naming));
        Guid[] personIds = [.. naming.GetProperty("results")[0].GetProperty("personIds").EnumerateArray().Select(p => p.GetGuid())];
        Assert.Equal(baptism.Persons.Values.ToHashSet(), personIds.ToHashSet());
        Assert.NotEqual(JsonValueKind.Null, naming.GetProperty("results")[0].GetProperty("date").ValueKind);
        Assert.Empty(CitationIds(await WebTestClient.GetOkAsync(web, $"/api/citations?personId={Guid.NewGuid()}", ct)));

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/citations?limit=1", ct);
        Assert.Equal([marriage.CitationId], CitationIds(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, "/api/citations?q=", "invalid_query", ct);
        await AssertBadRequestAsync(web, "/api/citations?limit=51", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/citations", ct)).StatusCode);
    }

    [Fact]
    public async Task The_person_list_gives_the_persons_added_last_with_their_preferred_names()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid jose = await McpTestClient.CreatePersonAsync(client, "José Alagón", ct);
        Guid josefa = await McpTestClient.CreatePersonAsync(client, "Josefa Ramasola", ct);
        Guid maria = await McpTestClient.CreatePersonAsync(client, "Maria Cruz", ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/persons", ct);
        Assert.Equal("person", all.GetProperty("kind").GetString());
        Assert.Equal([maria, josefa, jose], Ids(all));
        Assert.Equal("Maria Cruz", all.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(all.GetProperty("truncated").GetBoolean());

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/persons?limit=2", ct);
        Assert.Equal([maria, josefa], Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, "/api/persons?limit=0", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/persons", ct)).StatusCode);
    }

    [Fact]
    public async Task The_place_list_gives_the_places_added_last()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid bohol = await McpTestClient.CreatePlaceAsync(client, "Bohol", null, ct);
        Guid maribojoc = await McpTestClient.CreatePlaceAsync(client, "Maribojoc", bohol, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/places", ct);
        Assert.Equal("place", all.GetProperty("kind").GetString());
        Assert.Equal([maribojoc, bohol], Ids(all));
        Assert.Equal("Maribojoc", all.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(bohol, all.GetProperty("results")[0].GetProperty("parentPlaceId").GetGuid());
        Assert.False(all.GetProperty("truncated").GetBoolean());

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/places?limit=1", ct);
        Assert.Equal([maribojoc], Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, "/api/places?limit=0", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/places", ct)).StatusCode);
    }

    [Fact]
    public async Task The_repositories_added_last_are_listed_newest_first_and_found_by_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        Task<Guid> CreateAsync(string name) => WebTestClient.CreateAsync(web, "/api/repositories", new { name }, ct);

        Guid archivoA = await CreateAsync("Archivo A");
        Guid biblioteca = await CreateAsync("Biblioteca");
        Guid archivoC = await CreateAsync("Archivo C");

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/repositories", ct);
        Assert.Equal("repository", all.GetProperty("kind").GetString());
        Assert.Equal([archivoC, biblioteca, archivoA], Ids(all));
        Assert.Equal("Archivo C", all.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(all.GetProperty("truncated").GetBoolean());

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/repositories?limit=2", ct);
        Assert.Equal([archivoC, biblioteca], Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        JsonElement found = await WebTestClient.GetOkAsync(web, "/api/search?kind=repository&q=archivo", ct);
        Assert.Equal("repository", found.GetProperty("kind").GetString());
        Assert.Equal([archivoA, archivoC], Ids(found));
        Assert.Equal(
            ["Archivo A", "Archivo C"],
            found.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!).ToArray());

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/repositories", ct)).StatusCode);
    }

    [Fact]
    public async Task The_source_list_gives_the_sources_added_last()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        async Task<Guid> SourceOfAsync(LoadedCitation citation) =>
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct)).GetProperty("source").GetProperty("id").GetGuid();
        Guid baptisms = await SourceOfAsync(baptism);
        Guid marriages = await SourceOfAsync(marriage);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/sources", ct);
        Assert.Equal("source", all.GetProperty("kind").GetString());
        Assert.Equal([marriages, baptisms], Ids(all));
        Assert.Contains("Religious Marriage Records", all.GetProperty("results")[0].GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.False(all.GetProperty("truncated").GetBoolean());

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/sources?limit=1", ct);
        Assert.Equal([marriages], Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());

        await AssertBadRequestAsync(web, "/api/sources?limit=51", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/sources", ct)).StatusCode);
    }

    [Fact]
    public async Task The_file_list_gives_the_source_files_uploaded_last_with_their_source_and_repositories()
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
        Guid repositoryId = Assert.Single(citation.GetProperty("source").GetProperty("holdings").EnumerateArray()).GetProperty("repositoryId").GetGuid();

        HttpResponseMessage image = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?fileName=scan.png", TestMedia.Png(), "image/png", true, ct);
        image.EnsureSuccessStatusCode();
        byte[] aBytes = "%PDF-1.7 a"u8.ToArray();
        Guid a = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, aBytes, "a.pdf", ct, name: "First");
        Guid b = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "b archive"u8.ToArray(), "b.zip", ct);
        Guid c = await TestMedia.UploadToSourceAsync(web, sourceId, holdingId, "%PDF-1.7 c"u8.ToArray(), "c.pdf", ct);
        (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/media/{c}", null, ct)).EnsureSuccessStatusCode();

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/files", ct);
        Assert.Equal("file", all.GetProperty("kind").GetString());
        Assert.Equal([b, a], Ids(all));
        Assert.False(all.GetProperty("truncated").GetBoolean());
        JsonElement hit = all.GetProperty("results")[1];
        Assert.Equal("application/pdf", hit.GetProperty("contentType").GetString());
        Assert.Equal(aBytes.Length, hit.GetProperty("byteSize").GetInt64());
        Assert.Equal(sourceId, hit.GetProperty("sourceId").GetGuid());
        Assert.Equal([repositoryId], hit.GetProperty("repositoryIds").EnumerateArray().Select(r => r.GetGuid()).ToArray());
        JsonElement untrusted = hit.GetProperty("untrusted");
        Assert.Equal("First", untrusted.GetProperty("nameAsWritten").GetString());
        Assert.Equal("a.pdf", untrusted.GetProperty("originalFileName").GetString());
        Assert.Equal("Register", untrusted.GetProperty("sourceTitle").GetString());
        Assert.Equal(["Register Archive"], untrusted.GetProperty("repositoryNames").EnumerateArray().Select(r => r.GetString()).ToArray());

        JsonElement limited = await WebTestClient.GetOkAsync(web, "/api/files?limit=1", ct);
        Assert.Equal([b], Ids(limited));
        Assert.True(limited.GetProperty("truncated").GetBoolean());
        await AssertBadRequestAsync(web, "/api/files?limit=51", "invalid_value", ct);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/files", ct)).StatusCode);

        JsonElement source = (await WebTestClient.GetOkAsync(web, "/api/sources?limit=1", ct)).GetProperty("results")[0];
        Assert.False(source.TryGetProperty("contentType", out _));
        Assert.False(source.GetProperty("untrusted").TryGetProperty("originalFileName", out _));
    }

    [Fact]
    public async Task The_file_list_gives_each_file_s_repositories_and_none_for_a_file_without_a_holding()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User owner) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);
        (Guid sourceId, Guid[] holdings) = await RestMediaTests.CreateSourceAsync(web, ["Zeta Archive", "Alpha Library"], ct);
        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Guid[] repositoryIds = page.GetProperty("holdings").EnumerateArray().Select(h => h.GetProperty("repositoryId").GetGuid()).ToArray();

        Guid both = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 both"u8.ToArray(), "both.pdf", ct);
        (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/media/{both}", new { name = (string?)null, holdingIds = holdings }, ct)).EnsureSuccessStatusCode();
        Guid none = await TestMedia.UploadToSourceAsync(web, sourceId, null, "%PDF-1.7 none"u8.ToArray(), "none.pdf", ct);
        Guid alpha = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[1], "%PDF-1.7 alpha"u8.ToArray(), "alpha.pdf", ct);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/files", ct);
        Assert.Equal([alpha, none, both], Ids(all));
        JsonElement[] hits = all.GetProperty("results").EnumerateArray().ToArray();
        Assert.Equal([[repositoryIds[1]], [], [repositoryIds[1], repositoryIds[0]]], hits.Select(h => h.GetProperty("repositoryIds").EnumerateArray().Select(r => r.GetGuid()).ToArray()));
        Assert.Equal([["Alpha Library"], [], ["Alpha Library", "Zeta Archive"]], hits.Select(h => h.GetProperty("untrusted").GetProperty("repositoryNames").EnumerateArray().Select(r => r.GetString()!).ToArray()));
        Assert.All(hits, h => Assert.Equal(sourceId, h.GetProperty("sourceId").GetGuid()));
    }

    private static async Task AssertBadRequestAsync(HttpClient web, string url, string code, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    private static Guid[] CitationIds(JsonElement result) =>
        result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("citationId").GetGuid()).ToArray();

    private static Guid[] Ids(JsonElement result) =>
        result.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray();
}