using System.Net;
using System.Text.Json;

using Kapwa.Core;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class PlaceMapTests(PostgresFixture postgres)
{
    private const string Map = "/api/places/map";

    [Fact]
    public async Task Places_map_rolls_up_unmapped_children_filters_effective_dates_and_excludes_masked_facts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);

        Guid town;
        Guid parish;
        Guid house;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid country = await seed.PlaceAsync("France");
            town = await seed.PlaceAsync("Lyon", country, 45.764m, 4.8357m);
            parish = await seed.PlaceAsync("Saint-Jean", town);
            Guid village = await seed.PlaceAsync("Village");
            house = await seed.PlaceAsync("House", town, 45.75m, 4.85m);

            Guid al = await seed.PersonAsync("Al Reyes");
            await seed.FactAsync("birth", al, "child", town, "1880");
            Guid residence = await seed.FactAsync("residence", al, "subject", parish);
            await seed.CiteAsync(residence, "1895");
            await seed.FactAsync("death", al, "subject", village, "1910");
            Guid lia = await seed.PersonAsync("Lia Reyes");
            await seed.FactAsync("birth", lia, "child", house, "2001");
        }

        JsonElement all = await WebTestClient.GetOkAsync(instance.Editor, Map, ct);
        Assert.Equal([house, town], PinIds(all));
        Assert.Equal(1, Unmapped(all));
        Assert.Equal(["birth", "residence", "death"], all.GetProperty("availableFactTypes").EnumerateArray().Select(t => t.GetString()));
        JsonElement townPin = Pin(all, town);
        AssertCounts(townPin, direct: 1, rolledUp: 1, places: 1);
        Assert.Equal(45.764m, townPin.GetProperty("latitude").GetDecimal());
        Assert.Equal(4.8357m, townPin.GetProperty("longitude").GetDecimal());
        Assert.Equal(1, townPin.GetProperty("depth").GetInt32());
        Assert.Equal("Lyon", townPin.GetProperty("untrusted").GetProperty("name").GetString());
        Assert.Equal("France", townPin.GetProperty("untrusted").GetProperty("parentPath").GetString());
        JsonElement within = Assert.Single(townPin.GetProperty("rolledUpPlaces").EnumerateArray());
        Assert.Equal(parish, within.GetProperty("id").GetGuid());
        Assert.Equal(1, within.GetProperty("factCount").GetInt32());
        Assert.Equal("Saint-Jean", within.GetProperty("untrusted").GetProperty("name").GetString());

        // The residence has no date of its own, and counts by that of the record cited for it.
        JsonElement nineties = await WebTestClient.GetOkAsync(instance.Editor, $"{Map}?yearFrom=1890&yearTo=1900", ct);
        Assert.Equal([town], PinIds(nineties));
        AssertCounts(Pin(nineties, town), direct: 0, rolledUp: 1, places: 1);
        Assert.Equal(0, Unmapped(nineties));

        JsonElement here = await WebTestClient.GetOkAsync(instance.Editor, $"{Map}?includeRolledUp=false", ct);
        Assert.Equal([house, town], PinIds(here));
        AssertCounts(Pin(here, town), direct: 1, rolledUp: 0, places: 0);
        Assert.Empty(Pin(here, town).GetProperty("rolledUpPlaces").EnumerateArray());
        Assert.Equal(1, Unmapped(here));
        Assert.Empty(PinIds(await WebTestClient.GetOkAsync(instance.Editor, $"{Map}?yearFrom=1890&yearTo=1900&includeRolledUp=false", ct)));

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(instance.Admin, Audience("masked"), Audience("masked"), ct)).StatusCode);
        foreach (HttpClient masked in new[] { anonymous, instance.Guest })
        {
            JsonElement seen = await WebTestClient.GetOkAsync(masked, Map, ct);
            Assert.Equal([town], PinIds(seen));
            AssertCounts(Pin(seen, town), direct: 1, rolledUp: 1, places: 1);
            Assert.Equal(1, Unmapped(seen));
        }
    }

    [Fact]
    public async Task Filters_keep_the_facts_of_the_types_and_years_asked_for_and_refuse_what_they_cannot_read()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid town = await seed.PlaceAsync("Lyon", null, 45.764m, 4.8357m);
            Guid al = await seed.PersonAsync("Al Reyes");
            await seed.FactAsync("birth", al, "child", town, "abt 1880");
            await seed.FactAsync("death", al, "subject", town, "bet 1910 and 1912");
            // Only a state goes by the date of its record: this burial stays undated.
            await seed.CiteAsync(await seed.FactAsync("burial", al, "subject", town), "1895");
            // A state's own date goes before its record's, and the source's date stands in for a record without one.
            await seed.CiteAsync(await seed.FactAsync("occupation", al, "subject", town, "1930"), "1895");
            await seed.CiteAsync(await seed.FactAsync("military_service", al, "subject", town), null, sourceDate: "1950");
            await seed.CiteAsync(await seed.FactAsync("residence", al, "subject", town), "1970", isPrivate: true);
        }

        async Task AssertCountAsync(HttpClient web, string query, int count)
        {
            JsonElement answer = await WebTestClient.GetOkAsync(web, $"{Map}?{query}", ct);
            Assert.Equal(count, answer.GetProperty("pins").EnumerateArray().Sum(p => p.GetProperty("directFactCount").GetInt32()));
        }

        await AssertCountAsync(instance.Editor, "", 6);
        await AssertCountAsync(instance.Editor, "type=birth", 1);
        await AssertCountAsync(instance.Editor, "type=birth,death&yearTo=1900", 1);
        await AssertCountAsync(instance.Editor, "yearFrom=1885&yearTo=1890", 1);
        await AssertCountAsync(instance.Editor, "yearFrom=1891&yearTo=1909", 0);
        await AssertCountAsync(instance.Editor, "yearFrom=1912&yearTo=1912", 1);
        await AssertCountAsync(instance.Editor, "yearFrom=1930&yearTo=1930", 1);
        await AssertCountAsync(instance.Editor, "yearFrom=1950&yearTo=1950", 1);
        await AssertCountAsync(instance.Editor, "yearFrom=1960", 1);
        await AssertCountAsync(instance.Editor, "yearTo=9999", 5);
        JsonElement filtered = await WebTestClient.GetOkAsync(instance.Editor, $"{Map}?type=birth", ct);
        Assert.Equal(6, filtered.GetProperty("availableFactTypes").GetArrayLength());

        // A guest is told of no private record, so the fact that rests on one alone has no date for them.
        await AssertCountAsync(instance.Guest, "", 6);
        await AssertCountAsync(instance.Guest, "yearFrom=1960", 0);

        foreach (string bad in new[] { "type=party", "yearFrom=0", "yearTo=10000", "yearFrom=x", "yearFrom=1900&yearTo=1890", "includeRolledUp=maybe" })
        {
            HttpResponseMessage refused = await instance.Editor.GetAsync($"{Map}?{bad}", ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("invalid_value", await refused.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Facts_go_to_the_nearest_place_above_with_coordinates_and_a_loop_of_places_has_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid town;
        Guid[] streets = new Guid[7];
        Guid loop;
        Guid inLoop;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid country = await seed.PlaceAsync("France", null, 46m, 2m);
            town = await seed.PlaceAsync("Lyon", country, 45.764m, 4.8357m);
            Guid parish = await seed.PlaceAsync("Saint-Jean", town);
            loop = await seed.PlaceAsync("Loop");
            inLoop = await seed.PlaceAsync("In the loop", loop);
            Guid al = await seed.PersonAsync("Al Reyes");
            for (int i = 0; i < streets.Length; i++)
            {
                streets[i] = await seed.PlaceAsync($"Street {i}", parish);
                await seed.FactAsync("residence", al, "subject", streets[i]);
            }

            await seed.FactAsync("occupation", al, "subject", streets[6]);
            await seed.FactAsync("occupation", al, "subject", loop);
            await seed.FactAsync("residence", al, "subject", inLoop);
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Places.Where(p => p.Id == loop).ExecuteUpdateAsync(s => s.SetProperty(p => p.ParentPlaceId, inLoop), ct);
        }

        JsonElement map = await WebTestClient.GetOkAsync(instance.Editor, Map, ct);
        Assert.Equal([town], PinIds(map));
        AssertCounts(Pin(map, town), direct: 0, rolledUp: 8, places: 7);
        Assert.Equal(
            [streets[6], .. streets[..4]],
            Pin(map, town).GetProperty("rolledUpPlaces").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        Assert.Equal(2, Unmapped(map));
    }

    private static List<Guid> PinIds(JsonElement map) =>
        [.. map.GetProperty("pins").EnumerateArray().Select(p => p.GetProperty("placeId").GetGuid())];

    private static JsonElement Pin(JsonElement map, Guid placeId) =>
        map.GetProperty("pins").EnumerateArray().Single(p => p.GetProperty("placeId").GetGuid() == placeId);

    private static int Unmapped(JsonElement map) => map.GetProperty("unmappedPlaceCount").GetInt32();

    private static void AssertCounts(JsonElement pin, int direct, int rolledUp, int places) =>
        Assert.Equal(
            (direct, rolledUp, places),
            (pin.GetProperty("directFactCount").GetInt32(), pin.GetProperty("rolledUpFactCount").GetInt32(), pin.GetProperty("rolledUpPlaceCount").GetInt32()));
}
