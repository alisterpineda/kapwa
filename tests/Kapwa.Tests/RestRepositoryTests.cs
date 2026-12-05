using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class RestRepositoryTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_repository_is_created_and_renamed_and_reads_with_the_sources_that_list_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Task<Guid> CreateSourceAsync(string title, string repositoryName, string? note) =>
            WebTestClient.CreateAsync(web, "/api/sources", new { title, holdings = new[] { new { repositoryName, note } } }, ct);

        Guid diocese = await WebTestClient.CreateAsync(web, "/api/repositories", new { name = "Diocese of Tagbilaran", notes = "Parish books" }, ct);
        Guid zamora = await CreateSourceAsync("Zamora burials", "Diocese of Tagbilaran", null);
        Guid albur = await CreateSourceAsync("Albur baptisms", "Diocese of Tagbilaran", "film 2");
        await CreateSourceAsync("Loon marriages", "Archivo", "film 3");

        JsonElement page = await WebTestClient.GetOkAsync(web, $"/api/repositories/{diocese}", ct);
        Assert.Equal("Diocese of Tagbilaran", page.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("Parish books", page.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement[] sources = page.GetProperty("sources").EnumerateArray().ToArray();
        Assert.Equal([albur, zamora], sources.Select(s => s.GetProperty("sourceId").GetGuid()).ToArray());
        Assert.Equal(["Albur baptisms", "Zamora burials"], sources.Select(s => s.GetProperty("untrusted").GetProperty("title").GetString()!).ToArray());
        Assert.Equal("film 2", sources[0].GetProperty("untrusted").GetProperty("note").GetString());
        Assert.Equal(JsonValueKind.Null, sources[1].GetProperty("untrusted").GetProperty("note").ValueKind);

        HttpResponseMessage renamed = await SendAsync(HttpMethod.Put, $"/api/repositories/{diocese}", new { name = "Archdiocese of Cebu", notes = "Moved" });
        Assert.Equal(HttpStatusCode.NoContent, renamed.StatusCode);
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/repositories/{diocese}", ct);
        Assert.Equal("Archdiocese of Cebu", after.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("Moved", after.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement source = await WebTestClient.GetOkAsync(web, $"/api/sources/{albur}", ct);
        Assert.Equal("Archdiocese of Cebu", source.GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());

        HttpResponseMessage missing = await web.GetAsync($"/api/repositories/{Guid.NewGuid()}", ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("repository_not_found", (await missing.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/repositories/{diocese}", ct)).StatusCode);
    }

    [Fact]
    public async Task A_repository_keeps_a_url_until_a_save_leaves_it_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task<JsonElement> UrlAsync(Guid id) =>
            (await WebTestClient.GetOkAsync(web, $"/api/repositories/{id}", ct)).GetProperty("untrusted").GetProperty("url");

        Guid id = await WebTestClient.CreateAsync(web, "/api/repositories", new { name = "Archivo", url = "https://archive.example/" }, ct);
        Assert.Equal("https://archive.example/", (await UrlAsync(id)).GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/repositories/{id}", new { name = "Archivo", url = "https://archive.example/new" })).StatusCode);
        Assert.Equal("https://archive.example/new", (await UrlAsync(id)).GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Put, $"/api/repositories/{id}", new { name = "Archivo" })).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await UrlAsync(id)).ValueKind);

        HttpResponseMessage refused = await SendAsync(HttpMethod.Post, "/api/repositories", new { name = "Biblioteca", url = new string('u', 513) });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_text", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(1, await new TestDb(connectionString).CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
    }

    [Fact]
    public async Task A_repository_cannot_take_the_name_of_another()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        async Task AssertRefusedAsync(HttpResponseMessage response, string code)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        await WebTestClient.CreateAsync(web, "/api/repositories", new { name = "Archivo" }, ct);
        Guid secondId = await WebTestClient.CreateAsync(web, "/api/repositories", new { name = "Biblioteca" }, ct);

        await AssertRefusedAsync(await SendAsync(HttpMethod.Post, "/api/repositories", new { name = "Archivo" }), "repository_exists");
        await AssertRefusedAsync(await SendAsync(HttpMethod.Put, $"/api/repositories/{secondId}", new { name = "Archivo" }), "repository_exists");
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(HttpMethod.Post, "/api/repositories", new { name = " " })).StatusCode);

        JsonElement unchanged = await WebTestClient.GetOkAsync(web, $"/api/repositories/{secondId}", ct);
        Assert.Equal("Biblioteca", unchanged.GetProperty("untrusted").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_repository_is_deleted_only_once_no_source_lists_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) => WebTestClient.SendJsonAsync(web, method, url, body, ct);

        Guid sourceId = await WebTestClient.CreateAsync(
            web,
            "/api/sources",
            new { title = "Maribojoc baptisms", holdings = new[] { new { repositoryName = "Parish" }, new { repositoryName = "FamilySearch" } } },
            ct);
        JsonElement source = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct);
        Dictionary<string, Guid> repositoryIds = source.GetProperty("holdings").EnumerateArray().ToDictionary(
            h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()!,
            h => h.GetProperty("repositoryId").GetGuid());
        Guid parish = repositoryIds["Parish"];
        Guid familySearch = repositoryIds["FamilySearch"];

        HttpResponseMessage refused = await SendAsync(HttpMethod.Delete, $"/api/repositories/{parish}");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("record_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        await WebTestClient.GetOkAsync(web, $"/api/repositories/{parish}", ct);

        HttpResponseMessage saved = await SendAsync(
            HttpMethod.Put,
            $"/api/sources/{sourceId}",
            new { title = "Maribojoc baptisms", holdings = new[] { new { repositoryName = "FamilySearch" } } });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/repositories/{parish}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/repositories/{parish}", ct)).StatusCode);
        await WebTestClient.GetOkAsync(web, $"/api/repositories/{familySearch}", ct);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/repositories/{Guid.NewGuid()}")).StatusCode);
    }
}
