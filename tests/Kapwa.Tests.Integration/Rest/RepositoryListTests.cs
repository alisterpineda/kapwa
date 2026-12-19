using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class RepositoryListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_filters_sorts_counts_and_pages_repositories()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        Seed seed = await SeedAsync(factory, editor, ct);

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/repositories/list", ct);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal([seed.Third, seed.Second, seed.First], Ids(all));

        JsonElement first = Row(all, seed.First);
        Assert.Equal("FamilySearch", first.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("https://familysearch.org", first.GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal(2, first.GetProperty("sourceCount").GetInt32());

        // Sorting.
        Assert.Equal([seed.Third, seed.First, seed.Second], await IdsAsync(web, "sort=name", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=sources&dir=desc", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=added&dir=asc", ct));

        // Search and filters.
        Assert.Equal([seed.First], await IdsAsync(web, "q=family", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "sources=has", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, "sources=none", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "link=has", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, "link=none", ct));

        // Viewer reads the same repositories.
        JsonElement viewerAll = await WebTestClient.GetOkAsync(viewerWeb, "/api/repositories/list", ct);
        Assert.Equal(3, viewerAll.GetProperty("total").GetInt32());

        // Paging and 400s.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/repositories/list?pageSize=1&page=2", ct);
        Assert.Equal([seed.Second], Ids(page2));
        foreach (string bad in new[] { "sort=bad", "dir=up", "sources=yes", "link=no", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/repositories/list?{bad}", ct)).StatusCode);
        }
    }

    private sealed record Seed(Guid First, Guid Second, Guid Third);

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
                Guid first = await writes.CreateRepositoryAsync("FamilySearch", null, "https://familysearch.org", token);
                Guid second = await writes.CreateRepositoryAsync("Parish Archive", null, null, token);
                Guid third = await writes.CreateRepositoryAsync("Diocese Vault", null, null, token);

                Guid s1 = await writes.CreateSourceAsync("Source 1", null, null, token);
                Guid s2 = await writes.CreateSourceAsync("Source 2", null, null, token);
                await writes.CreateHoldingAsync(s1, first, null, null, token);
                await writes.CreateHoldingAsync(s2, first, null, null, token);

                seed = new Seed(first, second, third);
            },
            ct);
        return seed!;
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/repositories/list?{query}", ct));

    private static List<Guid> Ids(JsonElement list) =>
        [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
}
