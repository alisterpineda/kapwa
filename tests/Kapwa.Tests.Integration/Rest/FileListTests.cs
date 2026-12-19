using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class FileListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_filters_sorts_counts_facets_and_pages_source_files()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Seed seed = await SeedAsync(factory, editor, ct);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/files/list", ct);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal([seed.Third, seed.Second, seed.First], Ids(all));
        Assert.Equal(1, all.GetProperty("facets").GetProperty("type").GetProperty("pdf").GetInt32());
        Assert.Equal(1, all.GetProperty("facets").GetProperty("type").GetProperty("jpeg").GetInt32());
        Assert.Equal(1, all.GetProperty("facets").GetProperty("type").GetProperty("other").GetInt32());

        JsonElement first = Row(all, seed.First);
        Assert.Equal("Register scan", first.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("Baptism register", first.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        Assert.Equal(["FamilySearch"], [.. first.GetProperty("untrusted").GetProperty("repositoryNames").EnumerateArray().Select(x => x.GetString()!)]);

        // Sorting.
        Assert.Equal([seed.Third, seed.First, seed.Second], await IdsAsync(web, "sort=size", ct));
        Assert.Equal([seed.Second, seed.First, seed.Third], await IdsAsync(web, "sort=size&dir=desc", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=uploaded&dir=asc", ct));
        Assert.Equal([seed.Third, seed.Second, seed.First], await IdsAsync(web, "sort=name", ct));

        // Search matches name or original file name (not across newline).
        Assert.Equal([seed.First], await IdsAsync(web, "q=register", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "q=film123", ct));

        // Type facet filter keeps facet counts for other types.
        JsonElement pdfOnly = await WebTestClient.GetOkAsync(web, "/api/files/list?type=pdf", ct);
        Assert.Equal([seed.First], Ids(pdfOnly));
        Assert.Equal(1, pdfOnly.GetProperty("facets").GetProperty("type").GetProperty("jpeg").GetInt32());
        Assert.Equal([seed.Second, seed.First], await IdsAsync(web, "type=pdf,jpeg", ct));

        // Repository and source filters + option endpoints.
        Assert.Equal([seed.First], await IdsAsync(web, $"repository={seed.FamilySearch}", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, $"repository.not={seed.FamilySearch}", ct));
        Assert.Equal([seed.Second, seed.First], await IdsAsync(web, $"source={seed.BaptismSource}", ct));
        Assert.Equal([seed.Third], await IdsAsync(web, $"source.not={seed.BaptismSource}", ct));
        Assert.Equal(["FamilySearch:1"], await OptionsAsync(web, "repositories", "", ct));
        Assert.Equal(["Baptism register:2", "Burial register:1"], await OptionsAsync(web, "sources", "", ct));
        Assert.Equal(["Burial register:1"], await OptionsAsync(web, "sources", "find=burial", ct));

        // Paging and 400s.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/files/list?pageSize=1&page=2", ct);
        Assert.Equal([seed.Second], Ids(page2));
        foreach (string bad in new[] { "sort=bad", "dir=up", "type=mp4", "repository=bad", "source=bad", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/files/list?{bad}", ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Audiences_without_source_files_get_an_empty_list_and_empty_options()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        await SeedAsync(factory, editor, ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked", sourceFiles: false), Audience("visible", sourceFiles: true), ct)).StatusCode);

        // Viewer with sourceFiles=true sees all 3 files.
        Assert.Equal(3, (await WebTestClient.GetOkAsync(viewerWeb, "/api/files/list", ct)).GetProperty("total").GetInt32());

        // Visitor with sourceFiles=false sees 0 files and 0 options.
        JsonElement visitorList = await WebTestClient.GetOkAsync(anonymous, "/api/files/list", ct);
        Assert.Equal(0, visitorList.GetProperty("total").GetInt32());
        Assert.Empty(Ids(visitorList));
        Assert.Equal(0, visitorList.GetProperty("facets").GetProperty("type").GetProperty("pdf").GetInt32());
        Assert.Empty(await OptionsAsync(anonymous, "repositories", "", ct));
        Assert.Empty(await OptionsAsync(anonymous, "sources", "", ct));
    }

    private sealed record Seed(Guid FamilySearch, Guid BaptismSource, Guid BurialSource, Guid First, Guid Second, Guid Third);

    private static async Task<Seed> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        Seed? seed = null;
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                Guid fs = await writes.CreateRepositoryAsync("FamilySearch", null, null, token);
                Guid baptism = await writes.CreateSourceAsync("Baptism register", null, null, token);
                Guid holding = await writes.CreateHoldingAsync(baptism, fs, null, null, token);
                Guid burial = await writes.CreateSourceAsync("Burial register", null, null, token);

                Guid first = await writes.CreateSourceFileAsync(baptism, holding, "application/pdf", 5000, new string('1', 64), "Register scan", "film123.pdf", token);
                Guid second = await writes.CreateSourceFileAsync(baptism, null, "image/jpeg", 9000, new string('2', 64), "Photo cover", "cover.jpg", token);
                Guid third = await writes.CreateSourceFileAsync(burial, null, "application/octet-stream", 1000, new string('3', 64), "Notes", "notes.txt", token);

                seed = new Seed(fs, baptism, burial, first, second, third);
            },
            ct);
        return seed!;
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/files/list?{query}", ct));

    private static async Task<List<string>> OptionsAsync(HttpClient web, string facet, string query, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/files/list/{facet}?{query}", ct)).GetProperty("options").EnumerateArray()
            .Select(o => $"{o.GetProperty("untrusted").GetProperty("label").GetString()}:{o.GetProperty("count").GetInt32()}")];

    private static List<Guid> Ids(JsonElement list) =>
        [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
}
