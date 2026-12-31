using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class PersonMapTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Person_map_resolves_stops_redirects_merged_ids_and_withholds_masked_and_stripped_facts()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        using HttpClient anonymous = WebTestClient.Anonymous(instance.Factory);

        Guid town;
        Guid parish;
        Guid al;
        Guid twin;
        Guid lia;
        Guid birth;
        Guid residence;
        Guid marriage;
        Guid childBirth;
        Guid death;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid country = await seed.PlaceAsync("France");
            town = await seed.PlaceAsync("Lyon", country, 45.764m, 4.8357m);
            parish = await seed.PlaceAsync("Saint-Jean", town);
            Guid village = await seed.PlaceAsync("Village");
            Guid house = await seed.PlaceAsync("House", town, 45.75m, 4.85m);

            al = await seed.PersonAsync("Al Reyes");
            twin = await seed.PersonAsync("Al Reyes");
            lia = await seed.PersonAsync("Lia Cruz");
            Guid ben = await seed.PersonAsync("Ben Reyes");
            birth = await seed.FactAsync("birth", al, "child", town, "1930");
            residence = await seed.FactAsync("residence", al, "subject", parish);
            await seed.CiteAsync(residence, "1960");
            await seed.CiteAsync(residence, "1955");
            marriage = await seed.FactAsync("marriage", [(al, "spouse"), (lia, "spouse")], house, "1990");
            await seed.FactAsync("birth", lia, "child", house, "1965");
            childBirth = await seed.FactAsync("birth", ben, "child", town, "1952");
            await seed.AddParentAsync(childBirth, al);
            await seed.FactAsync("death", ben, "subject", null, "1953");
            death = await seed.FactAsync("death", al, "subject", town, "1999");
            await seed.FactAsync("burial", al, "subject", village, "1999");
        }

        JsonElement map = await MapAsync(instance.Editor, al, ct);
        Assert.Equal(al, map.GetProperty("id").GetGuid());
        Assert.False(map.GetProperty("masked").GetBoolean());
        Assert.Equal("Al Reyes", map.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equivalent(new[] { birth, residence, marriage, childBirth, death }, FactIds(map), strict: true);
        // The burial, at a place with no coordinates anywhere above it.
        Assert.Equal(1, map.GetProperty("unmappedFactCount").GetInt32());

        JsonElement born = Stop(map, birth);
        Assert.Equal("birth", born.GetProperty("type").GetString());
        Assert.Equal("1930", born.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("1930-01-01", born.GetProperty("effectiveSortDate").GetString());
        Assert.Equal(town, born.GetProperty("placeId").GetGuid());
        Assert.Equal(town, born.GetProperty("mappedPlaceId").GetGuid());
        Assert.Equal(1, born.GetProperty("mappedPlaceDepth").GetInt32());
        Assert.Equal(45.764m, born.GetProperty("latitude").GetDecimal());
        Assert.Equal(4.8357m, born.GetProperty("longitude").GetDecimal());
        Assert.False(born.GetProperty("isApproximate").GetBoolean());
        Assert.True(born.GetProperty("isOwnFact").GetBoolean());
        Assert.False(Stop(map, childBirth).GetProperty("isOwnFact").GetBoolean());
        Assert.False(Stop(map, childBirth).GetProperty("isAlternative").GetBoolean());

        // Undated itself, the residence stands at the earliest of its records, and at the place around its own.
        JsonElement lived = Stop(map, residence);
        Assert.Equal(JsonValueKind.Null, ValueOf(lived, "date"));
        Assert.Equal("1955", lived.GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal("1955-01-01", lived.GetProperty("effectiveSortDate").GetString());
        Assert.True(lived.GetProperty("isApproximate").GetBoolean());
        Assert.Equal(parish, lived.GetProperty("placeId").GetGuid());
        Assert.Equal(town, lived.GetProperty("mappedPlaceId").GetGuid());
        JsonElement text = lived.GetProperty("untrusted");
        Assert.Equal("Saint-Jean", text.GetProperty("placeName").GetString());
        Assert.Equal("Lyon, France", text.GetProperty("parentPath").GetString());
        Assert.Equal("Lyon", text.GetProperty("mappedPlaceName").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(instance.Admin, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(instance.Admin, Audience("masked"), Audience("masked"), ct)).StatusCode);
        foreach (HttpClient masked in new[] { anonymous, instance.Guest })
        {
            JsonElement seen = await MapAsync(masked, al, ct);
            Assert.False(seen.GetProperty("masked").GetBoolean());
            Assert.Equivalent(new[] { birth, residence, childBirth, death }, FactIds(seen), strict: true);
            Assert.Equal(1, seen.GetProperty("unmappedFactCount").GetInt32());

            JsonElement living = await MapAsync(masked, lia, ct);
            Assert.True(living.GetProperty("masked").GetBoolean());
            Assert.DoesNotContain("Lia", living.GetProperty("untrusted").GetProperty("nameAsWritten").GetString(), StringComparison.Ordinal);
            Assert.Empty(FactIds(living));
            Assert.Equal(0, living.GetProperty("unmappedFactCount").GetInt32());
            Assert.True((await WebTestClient.GetOkAsync(masked, $"/api/persons/{lia}", ct)).GetProperty("masked").GetBoolean());
            Assert.False((await WebTestClient.GetOkAsync(masked, $"/api/persons/{al}", ct)).GetProperty("masked").GetBoolean());
        }

        Assert.False((await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{lia}", ct)).GetProperty("masked").GetBoolean());

        JsonElement preview = await WebTestClient.GetOkAsync(instance.Editor, $"/api/persons/{twin}/merge-preview?into={al}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            instance.Editor, HttpMethod.Post, $"/api/persons/{twin}/merge", new { intoPersonId = al, fingerprint = preview.GetProperty("fingerprint").GetString() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);
        HttpResponseMessage redirect = await instance.Editor.GetAsync($"/api/persons/{twin}/map", ct);
        Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
        Assert.Equal($"/api/persons/{al}/map", redirect.Headers.Location?.OriginalString);

        HttpResponseMessage unknown = await instance.Editor.GetAsync($"/api/persons/{Guid.NewGuid()}/map", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("person_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Later_accounts_of_what_happens_once_are_alternatives_also_when_the_first_has_no_place()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid al;
        Guid otherBirth;
        Guid otherDeath;
        Guid[] firsts;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid town = await seed.PlaceAsync("Lyon", null, 45.764m, 4.8357m);
            al = await seed.PersonAsync("Al Reyes");
            Guid ben = await seed.PersonAsync("Ben Reyes");
            // The child's birth is no account of the person's own.
            Guid childBirth = await seed.FactAsync("birth", ben, "child", town, "1900");
            await seed.AddParentAsync(childBirth, al);
            Guid birth = await seed.FactAsync("birth", al, "child", town, "1880");
            otherBirth = await seed.FactAsync("birth", al, "child", town, "1879");
            await seed.FactAsync("death", al, "subject", null, "1950");
            otherDeath = await seed.FactAsync("death", al, "subject", town, "1951");
            Guid home = await seed.FactAsync("residence", al, "subject", town, "1900");
            Guid laterHome = await seed.FactAsync("residence", al, "subject", town, "1910");
            firsts = [childBirth, birth, home, laterHome];
        }

        JsonElement map = await MapAsync(instance.Editor, al, ct);
        Assert.Equivalent(new[] { otherBirth, otherDeath }.Concat(firsts).ToArray(), FactIds(map), strict: true);
        Assert.All(new[] { otherBirth, otherDeath }, id => Assert.True(Stop(map, id).GetProperty("isAlternative").GetBoolean()));
        Assert.All(firsts, id => Assert.False(Stop(map, id).GetProperty("isAlternative").GetBoolean()));
        // A fact with no place has nowhere to be drawn, so it is not counted as missing from the map.
        Assert.Equal(0, map.GetProperty("unmappedFactCount").GetInt32());
    }

    [Fact]
    public async Task A_record_hidden_from_the_reader_dates_no_stop_and_a_loop_of_places_draws_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using TestInstance instance = await TestInstance.CreateAsync(postgres);
        Guid al;
        Guid residence;
        await using (AsyncServiceScope scope = instance.Factory.Services.CreateAsyncScope())
        {
            MapSeeder seed = new(scope.ServiceProvider, instance.Actor, ct);
            Guid town = await seed.PlaceAsync("Lyon", null, 45.764m, 4.8357m);
            Guid loop = await seed.PlaceAsync("Loop");
            Guid inLoop = await seed.PlaceAsync("In the loop", loop);
            al = await seed.PersonAsync("Al Reyes");
            residence = await seed.FactAsync("residence", al, "subject", town);
            await seed.CiteAsync(residence, "1895", isPrivate: true);
            await seed.FactAsync("birth", al, "child", inLoop, "1880");
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Places.Where(p => p.Id == loop).ExecuteUpdateAsync(s => s.SetProperty(p => p.ParentPlaceId, inLoop), ct);
        }

        JsonElement full = await MapAsync(instance.Editor, al, ct);
        Assert.Equal([residence], FactIds(full));
        Assert.Equal(1, full.GetProperty("unmappedFactCount").GetInt32());
        Assert.Equal("1895-01-01", Stop(full, residence).GetProperty("effectiveSortDate").GetString());

        JsonElement guest = await MapAsync(instance.Guest, al, ct);
        Assert.Equal([residence], FactIds(guest));
        Assert.Equal(JsonValueKind.Null, ValueOf(Stop(guest, residence), "recordDate"));
        Assert.Equal(JsonValueKind.Null, ValueOf(Stop(guest, residence), "effectiveSortDate"));
    }

    private static Task<JsonElement> MapAsync(HttpClient web, Guid personId, CancellationToken ct) =>
        WebTestClient.GetOkAsync(web, $"/api/persons/{personId}/map", ct);

    private static Guid[] FactIds(JsonElement map) =>
        [.. map.GetProperty("stops").EnumerateArray().Select(s => s.GetProperty("factId").GetGuid())];

    private static JsonElement Stop(JsonElement map, Guid factId) =>
        map.GetProperty("stops").EnumerateArray().Single(s => s.GetProperty("factId").GetGuid() == factId);

    // Null whether the answer writes the field out as null or leaves it out.
    private static JsonValueKind ValueOf(JsonElement stop, string field) =>
        stop.TryGetProperty(field, out JsonElement value) ? value.ValueKind : JsonValueKind.Null;
}
