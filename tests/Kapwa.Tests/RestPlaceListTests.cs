using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.LivingSettings;

namespace Kapwa.Tests;

public class RestPlaceListTests(PostgresFixture postgres)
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

        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/places/list", ct);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal([seed.Maribojoc, seed.Bohol, seed.Philippines], Ids(all));

        JsonElement maribojoc = Row(all, seed.Maribojoc);
        Assert.Equal("Maribojoc", maribojoc.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("Bohol, Philippines", maribojoc.GetProperty("untrusted").GetProperty("parentPath").GetString());
        Assert.Equal(2, maribojoc.GetProperty("factCount").GetInt32());
        Assert.Equal(2, maribojoc.GetProperty("personCount").GetInt32());
        Assert.Equal(0, maribojoc.GetProperty("childCount").GetInt32());

        JsonElement bohol = Row(all, seed.Bohol);
        Assert.Equal("Philippines", bohol.GetProperty("untrusted").GetProperty("parentPath").GetString());
        Assert.Equal(1, bohol.GetProperty("childCount").GetInt32());

        // Sorting.
        Assert.Equal([seed.Bohol, seed.Maribojoc, seed.Philippines], await IdsAsync(web, "sort=name", ct));
        Assert.Equal([seed.Philippines, seed.Maribojoc, seed.Bohol], await IdsAsync(web, "sort=name&dir=desc", ct));
        Assert.Equal([seed.Maribojoc, seed.Bohol, seed.Philippines], await IdsAsync(web, "sort=parent", ct));
        Assert.Equal([seed.Maribojoc, seed.Bohol, seed.Philippines], await IdsAsync(web, "sort=facts&dir=desc", ct));
        Assert.Equal([seed.Maribojoc, seed.Bohol, seed.Philippines], await IdsAsync(web, "sort=people&dir=desc", ct));
        Assert.Equal([seed.Bohol, seed.Philippines, seed.Maribojoc], await IdsAsync(web, "sort=children&dir=desc", ct));

        // Search by main name and alternative name (carries writtenAs).
        Assert.Equal([seed.Maribojoc], await IdsAsync(web, "q=maribojoc", ct));
        JsonElement alt = await WebTestClient.GetOkAsync(web, "/api/places/list?q=malabohoc", ct);
        JsonElement altRow = Assert.Single(alt.GetProperty("results").EnumerateArray());
        Assert.Equal(seed.Maribojoc, altRow.GetProperty("id").GetGuid());
        Assert.Equal("Malabohoc", altRow.GetProperty("untrusted").GetProperty("writtenAs").GetString());

        // Filters.
        Assert.Equal([seed.Maribojoc], await IdsAsync(web, $"parent={seed.Bohol}", ct));
        Assert.Equal([seed.Bohol, seed.Philippines], await IdsAsync(web, $"parent.not={seed.Bohol}", ct));
        Assert.Equal([seed.Maribojoc], await IdsAsync(web, "facts=has", ct));
        Assert.Equal([seed.Bohol, seed.Philippines], await IdsAsync(web, "facts=none", ct));
        Assert.Equal([seed.Bohol, seed.Philippines], await IdsAsync(web, "children=has", ct));
        Assert.Equal([seed.Maribojoc], await IdsAsync(web, "children=none", ct));

        // Parents options endpoint.
        Assert.Equal(["Bohol:1", "Philippines:1"], await OptionsAsync(web, "", ct));
        Assert.Equal(["Bohol:1"], await OptionsAsync(web, "find=boh", ct));

        // Paging and 400s.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/places/list?pageSize=1&page=2", ct);
        Assert.Equal([seed.Bohol], Ids(page2));
        Assert.Equal(3, page2.GetProperty("total").GetInt32());
        foreach (string bad in new[] { "sort=bad", "dir=up", "facts=yes", "children=no", "parent=nope", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/places/list?{bad}", ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Protected_living_facts_do_not_leak_through_place_counts_filters_or_sorts()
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
        Seed seed = await SeedAsync(factory, editor, ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // Viewer with Masked (facts=false): Ana's birth at Maribojoc is protected, so only Al's death counts (1 fact, 1 person).
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("hidden"), Audience("masked", facts: false), ct)).StatusCode);
        JsonElement viewerList = await WebTestClient.GetOkAsync(viewerWeb, "/api/places/list", ct);
        JsonElement maribojocViewer = Row(viewerList, seed.Maribojoc);
        Assert.Equal(1, maribojocViewer.GetProperty("factCount").GetInt32());
        Assert.Equal(1, maribojocViewer.GetProperty("personCount").GetInt32());

        // Visitor with Hidden: same — Ana's birth is excluded from factCount and personCount.
        JsonElement visitorList = await WebTestClient.GetOkAsync(anonymous, "/api/places/list", ct);
        JsonElement maribojocVisitor = Row(visitorList, seed.Maribojoc);
        Assert.Equal(1, maribojocVisitor.GetProperty("factCount").GetInt32());
        Assert.Equal(1, maribojocVisitor.GetProperty("personCount").GetInt32());
    }

    private sealed record Seed(Guid Philippines, Guid Bohol, Guid Maribojoc);

    private static async Task<Seed> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        PlaceService places = services.GetRequiredService<PlaceService>();
        ConclusionService conclusions = services.GetRequiredService<ConclusionService>();

        Guid philippines = await places.CreateAsync(actor, "Philippines", null, null, null, ct);
        Guid bohol = await places.CreateAsync(actor, "Bohol", philippines, null, null, ct);
        Guid maribojoc = await places.CreateAsync(actor, "Maribojoc", bohol, ["Malabohoc"], null, ct);

        Guid al = (await conclusions.CreateAsync(
            actor,
            new NewConclusion("person", new NewPerson("Al Reyes", "male", [new NewNamePart("given", "Al"), new NewNamePart("paternal_surname", "Reyes")])),
            ct)).Id;
        await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("death", [new NewFactParticipant(al, "subject")], Date: "1950", PlaceId: maribojoc)), ct);

        Guid ana = (await conclusions.CreateAsync(
            actor,
            new NewConclusion("person", new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")])),
            ct)).Id;
        await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1995", PlaceId: maribojoc)), ct);

        return new Seed(philippines, bohol, maribojoc);
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/places/list?{query}", ct));

    private static async Task<List<string>> OptionsAsync(HttpClient web, string query, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/places/list/parents?{query}", ct)).GetProperty("options").EnumerateArray()
            .Select(o => $"{o.GetProperty("untrusted").GetProperty("label").GetString()}:{o.GetProperty("count").GetInt32()}")];

    private static List<Guid> Ids(JsonElement list) =>
        [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
}
