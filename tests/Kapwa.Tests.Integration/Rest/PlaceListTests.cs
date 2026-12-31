using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class PlaceListTests(PostgresFixture postgres)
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
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Seed seed = await SeedAsync(factory, editor, ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // A masked guest: Ana's birth at Maribojoc is withheld, so only Al's death counts (1 fact, 1 person).
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);
        JsonElement guestList = await WebTestClient.GetOkAsync(guestWeb, "/api/places/list", ct);
        JsonElement maribojocGuest = Row(guestList, seed.Maribojoc);
        Assert.Equal(1, maribojocGuest.GetProperty("factCount").GetInt32());
        Assert.Equal(1, maribojocGuest.GetProperty("personCount").GetInt32());

        // The public, masked: the same, Ana's birth is excluded from factCount and personCount.
        JsonElement publicList = await WebTestClient.GetOkAsync(anonymous, "/api/places/list", ct);
        JsonElement maribojocPublic = Row(publicList, seed.Maribojoc);
        Assert.Equal(1, maribojocPublic.GetProperty("factCount").GetInt32());
        Assert.Equal(1, maribojocPublic.GetProperty("personCount").GetInt32());
    }

    [Fact]
    public async Task Coordinates_filter_respects_presence_and_masked_visibility()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Seed seed = await SeedAsync(factory, admin, ct);

        // Bohol has no fact of its own, only Al's death in Maribojoc below it. The house holds a living person's birth and nothing else.
        Guid house;
        Guid empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = new(admin.Id, admin.UserName!, "test");
            PlaceService places = scope.ServiceProvider.GetRequiredService<PlaceService>();
            TestCreates creates = new(scope.ServiceProvider);
            await places.PatchAsync(actor, seed.Bohol, new PlacePatch(Latitude: 9.85m, Longitude: 124.14m), ct);
            house = (await places.CreateAsync(actor, new NewPlace("House", seed.Maribojoc, Latitude: 9.74m, Longitude: 123.84m), ct)).PlaceId;
            empty = (await places.CreateAsync(actor, new NewPlace("Empty", Latitude: 1m, Longitude: 2m), ct)).PlaceId;
            Guid lia = (await creates.PersonAsync(actor, new NewPerson("Lia Reyes", "female", [new NewNamePart("given", "Lia")]), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(lia, "child")], Date: "2001", PlaceId: house), ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked"), ct)).StatusCode);

        async Task AssertListAsync(HttpClient web, Guid[] has, Guid[] none)
        {
            Assert.Equal(has, await IdsAsync(web, "sort=name&coordinates=has", ct));
            Assert.Equal(none, await IdsAsync(web, "sort=name&coordinates=none", ct));
            JsonElement all = await WebTestClient.GetOkAsync(web, "/api/places/list?sort=name", ct);
            Assert.Equal(has, all.GetProperty("results").EnumerateArray().Where(r => r.GetProperty("hasCoordinates").GetBoolean()).Select(r => r.GetProperty("id").GetGuid()));
        }

        await AssertListAsync(adminWeb, [seed.Bohol, empty, house], [seed.Maribojoc, seed.Philippines]);
        await AssertListAsync(anonymous, [seed.Bohol], [empty, house, seed.Maribojoc, seed.Philippines]);
        Assert.Equal(["Philippines:1"], await OptionsAsync(anonymous, "coordinates=has", ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await adminWeb.GetAsync("/api/places/list?coordinates=yes", ct)).StatusCode);

        // Seen in full, living people hide no coordinates.
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("visible"), ct)).StatusCode);
        await AssertListAsync(anonymous, [seed.Bohol, empty, house], [seed.Maribojoc, seed.Philippines]);
    }

    private sealed record Seed(Guid Philippines, Guid Bohol, Guid Maribojoc);

    private static async Task<Seed> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        PlaceService places = services.GetRequiredService<PlaceService>();
        TestCreates creates = new(services);

        Guid philippines = (await places.CreateAsync(actor, new NewPlace("Philippines"), ct)).PlaceId;
        Guid bohol = (await places.CreateAsync(actor, new NewPlace("Bohol", philippines), ct)).PlaceId;
        Guid maribojoc = (await places.CreateAsync(actor, new NewPlace("Maribojoc", bohol, ["Malabohoc"]), ct)).PlaceId;

        Guid al = (await creates.PersonAsync(
            actor,
            new NewPerson("Al Reyes", "male", [new NewNamePart("given", "Al"), new NewNamePart("paternal_surname", "Reyes")]),
            ct)).PersonId;
        await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(al, "subject")], Date: "1950", PlaceId: maribojoc), ct);

        Guid ana = (await creates.PersonAsync(
            actor,
            new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")]),
            ct)).PersonId;
        await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1995", PlaceId: maribojoc), ct);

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
