using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class SourceListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_filters_sorts_counts_and_pages_what_an_editor_sees()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Seed seed = await SeedAsync(factory, editor, ct);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/sources/list", ct);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.True(all.GetProperty("showsFiles").GetBoolean());
        Assert.Equal([seed.Third, seed.Second, seed.First], Ids(all));

        JsonElement first = Row(all, seed.First);
        Assert.Equal("Baptism register", first.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("1880", first.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(2, first.GetProperty("repositoryCount").GetInt32());
        Assert.Equal(1, first.GetProperty("citationCount").GetInt32());
        Assert.Equal(1, first.GetProperty("fileCount").GetInt32());

        // Sorting.
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=title", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=date", ct));
        Assert.Equal([seed.Second, seed.First, seed.Third], await IdsAsync(web, "sort=date&dir=desc", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=repositories&dir=desc", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=citations&dir=desc", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=files&dir=desc", ct));

        // Search and filters.
        Assert.Equal([seed.Second], await IdsAsync(web, "q=burial", ct));
        Assert.Equal([seed.First], await IdsAsync(web, $"repository={seed.FamilySearch}", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, $"repository.not={seed.FamilySearch}", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "date=before:1900", ct));
        Assert.Equal([seed.Third], await IdsAsync(web, "date=unknown", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "citations=has", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "files=has", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, "files=none", ct));

        // Repository options endpoint.
        Assert.Equal(["FamilySearch:1", "Parish Archive:1"], await OptionsAsync(web, "", ct));
        Assert.Equal(["FamilySearch:1"], await OptionsAsync(web, "find=family", ct));

        // Paging and 400s.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/sources/list?pageSize=1&page=2", ct);
        Assert.Equal([seed.Second], Ids(page2));
        foreach (string bad in new[] { "sort=bad", "dir=up", "date=between:1920-1900", "citations=yes", "files=no", "repository=bad", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/sources/list?{bad}", ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Audiences_without_source_files_cannot_read_filter_or_sort_by_file_counts()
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

        // Viewer with sourceFiles=true sees file counts.
        JsonElement viewerList = await WebTestClient.GetOkAsync(viewerWeb, "/api/sources/list", ct);
        Assert.True(viewerList.GetProperty("showsFiles").GetBoolean());
        Assert.All(viewerList.GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Number, r.GetProperty("fileCount").ValueKind));

        // Visitor with sourceFiles=false gets showsFiles=false, null fileCount, and 400 on files filter/sort.
        JsonElement visitorList = await WebTestClient.GetOkAsync(anonymous, "/api/sources/list", ct);
        Assert.False(visitorList.GetProperty("showsFiles").GetBoolean());
        Assert.All(visitorList.GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("fileCount").ValueKind));
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync("/api/sources/list?files=has", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync("/api/sources/list?sort=files", ct)).StatusCode);
    }

    private sealed record Seed(Guid FamilySearch, Guid ParishArchive, Guid First, Guid Second, Guid Third);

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
                Guid parish = await writes.CreateRepositoryAsync("Parish Archive", null, null, token);

                Guid first = await writes.CreateSourceAsync(new("Baptism register", Date: "1880"), token);
                Guid holding = await writes.CreateHoldingAsync(first, fs, null, null, token);
                await writes.CreateHoldingAsync(first, parish, null, null, token);
                await writes.CreateCitationAsync(first, new CitationValues("p. 1", null, null, null), token);
                await writes.CreateSourceFileAsync(first, holding, "application/pdf", 1024, new string('c', 64), "scan.pdf", "scan.pdf", token);

                Guid second = await writes.CreateSourceAsync(new("Burial register", Date: "1910"), token);
                Guid third = await writes.CreateSourceAsync(new("Civil notes"), token);

                seed = new Seed(fs, parish, first, second, third);
            },
            ct);
        return seed!;
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/sources/list?{query}", ct));

    private static async Task<List<string>> OptionsAsync(HttpClient web, string query, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/sources/list/repositories?{query}", ct)).GetProperty("options").EnumerateArray()
            .Select(o => $"{o.GetProperty("untrusted").GetProperty("label").GetString()}:{o.GetProperty("count").GetInt32()}")];

    private static List<Guid> Ids(JsonElement list) =>
        [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
}
