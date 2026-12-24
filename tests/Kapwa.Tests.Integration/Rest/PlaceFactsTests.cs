using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class PlaceFactsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_facts_at_a_place_are_filtered_by_type_ordered_by_date_and_paged()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid place = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Maribojoc" }, ct);
        Guid other = await WebTestClient.CreateAsync(web, "/api/places", new { name = "Malabojoc" }, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, "Luis", ct);
        Guid residence;
        Guid lateBirth;
        Guid earlyBirth;
        Guid death;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            TestCreates creates = new(scope.ServiceProvider);
            async Task<Guid> AtPlaceAsync(string type, Guid person, string role, string? date) =>
                (await creates.FactAsync(actor, new NewFact(type, [new NewFactParticipant(person, role)], Date: date, PlaceId: place), ct)).FactId;

            residence = await AtPlaceAsync("residence", ana, "subject", null);
            lateBirth = await AtPlaceAsync("birth", pedro, "child", "1905");
            earlyBirth = await AtPlaceAsync("birth", ana, "child", "1890");
            death = await AtPlaceAsync("death", luis, "subject", "1900");
        }

        Task<JsonElement> FactsAsync(string query = "") => WebTestClient.GetOkAsync(web, $"/api/places/{place}/facts{query}", ct);
        static Guid[] Ids(JsonElement answer) => answer.GetProperty("results").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToArray();
        static int Total(JsonElement answer) => answer.GetProperty("total").GetInt32();
        static (string Type, int Count)[] Types(JsonElement answer) =>
            answer.GetProperty("types").EnumerateArray().Select(t => (t.GetProperty("type").GetString()!, t.GetProperty("count").GetInt32())).ToArray();
        (string, int)[] types = [("birth", 2), ("death", 1), ("residence", 1)];

        JsonElement all = await FactsAsync();
        Assert.Equal([earlyBirth, death, lateBirth, residence], Ids(all));
        Assert.Equal(4, Total(all));
        Assert.Equal(1, all.GetProperty("page").GetInt32());
        Assert.Equal(50, all.GetProperty("pageSize").GetInt32());
        Assert.Equal(types, Types(all));
        Assert.Empty(all.GetProperty("places").EnumerateArray());

        Assert.Equal([lateBirth, death, earlyBirth, residence], Ids(await FactsAsync("?dir=desc")));

        JsonElement births = await FactsAsync("?type=birth");
        Assert.Equal([earlyBirth, lateBirth], Ids(births));
        Assert.Equal(2, Total(births));
        Assert.Equal(types, Types(births));

        JsonElement second = await FactsAsync("?pageSize=2&page=2");
        Assert.Equal([lateBirth, residence], Ids(second));
        Assert.Equal(4, Total(second));

        JsonElement past = await FactsAsync("?page=2147483647");
        Assert.Empty(Ids(past));
        Assert.Equal(4, Total(past));
        Assert.Equal(types, Types(past));

        JsonElement none = await FactsAsync("?type=burial");
        Assert.Empty(Ids(none));
        Assert.Equal(0, Total(none));
        Assert.Equal(types, Types(none));

        foreach (string query in new[] { "?scope=all", "?dir=up", "?page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/places/{place}/facts{query}", ct)).StatusCode);
        }

        HttpResponseMessage unknown = await web.GetAsync($"/api/places/{Guid.NewGuid()}/facts", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("place_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/places/{other}/merge", new { intoPlaceId = place }, ct)).StatusCode);
        HttpResponseMessage redirect = await web.GetAsync($"/api/places/{other}/facts?dir=desc", ct);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Equal($"/api/places/{place}/facts?dir=desc", redirect.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_facts_within_a_place_come_from_every_level_below_with_their_paths()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<Guid> CreateAsync(string name, Guid? parent = null) => WebTestClient.CreateAsync(web, "/api/places", new { name, parentPlaceId = parent }, ct);
        Guid philippines = await CreateAsync("Philippines");
        Guid bohol = await CreateAsync("Bohol", philippines);
        Guid maribojoc = await CreateAsync("Maribojoc", bohol);
        Guid jandig = await CreateAsync("Jandig", maribojoc);
        Guid cebu = await CreateAsync("Cebu", philippines);
        Guid ana = await McpTestClient.CreatePersonAsync(client, "Ana", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, "Rosa", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, "Luis", ct);
        Guid atBohol;
        Guid atMaribojoc;
        Guid atJandig;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            TestCreates creates = new(scope.ServiceProvider);
            async Task<Guid> AtAsync(Guid place, string type, Guid person, string role, string date) =>
                (await creates.FactAsync(actor, new NewFact(type, [new NewFactParticipant(person, role)], Date: date, PlaceId: place), ct)).FactId;

            atBohol = await AtAsync(bohol, "birth", ana, "child", "1895");
            atMaribojoc = await AtAsync(maribojoc, "birth", pedro, "child", "1900");
            await AtAsync(cebu, "birth", rosa, "child", "1892");
            atJandig = await AtAsync(jandig, "death", luis, "subject", "1890");
        }

        Task<JsonElement> FactsAsync(string query) => WebTestClient.GetOkAsync(web, $"/api/places/{bohol}/facts{query}", ct);
        static Guid[] Ids(JsonElement answer) => answer.GetProperty("results").EnumerateArray().Select(f => f.GetProperty("id").GetGuid()).ToArray();
        static Dictionary<Guid, string[]> Places(JsonElement answer) =>
            answer.GetProperty("places").EnumerateArray().ToDictionary(
                p => p.GetProperty("id").GetGuid(),
                p => p.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToArray());

        JsonElement within = await FactsAsync("?scope=within");
        Assert.Equal([atJandig, atBohol, atMaribojoc], Ids(within));
        Assert.Equal(3, within.GetProperty("total").GetInt32());
        Assert.Equal(
            [("death", 1), ("birth", 2)],
            within.GetProperty("types").EnumerateArray().Select(t => (t.GetProperty("type").GetString()!, t.GetProperty("count").GetInt32())).ToArray());
        Dictionary<Guid, string[]> places = Places(within);
        Assert.Equal(new[] { jandig, maribojoc }.Order(), places.Keys.Order());
        Assert.Equal(["Jandig", "Maribojoc"], places[jandig]);
        Assert.Equal(["Maribojoc"], places[maribojoc]);

        JsonElement second = await FactsAsync("?scope=within&pageSize=1&page=2");
        Assert.Equal([atBohol], Ids(second));
        Assert.Empty(Places(second));

        Assert.Equal([atBohol], Ids(await FactsAsync("")));
    }
}
