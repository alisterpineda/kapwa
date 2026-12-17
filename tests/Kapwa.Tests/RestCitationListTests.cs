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

public class RestCitationListTests(PostgresFixture postgres)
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

        // Newest first by default, with source date fallback, name/unlinked/image counts and names preview.
        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/citations/list", ct);
        Assert.Equal(3, all.GetProperty("total").GetInt32());
        Assert.Equal([seed.Third, seed.Second, seed.First], Ids(all));

        JsonElement first = Row(all, seed.First);
        Assert.Equal("Baptism register", first.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        Assert.Equal("f. 12v", first.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("1880-05-01", first.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(2, first.GetProperty("nameCount").GetInt32());
        Assert.Equal(1, first.GetProperty("unlinkedCount").GetInt32());
        Assert.Equal(1, first.GetProperty("imageCount").GetInt32());
        Assert.Equal(["Al Reyes", "Padre Jose"], Names(first));

        // Second inherits its source's date (1905); Third has no date of its own or on its source.
        JsonElement second = Row(all, seed.Second);
        Assert.Equal("1905", second.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(1, second.GetProperty("nameCount").GetInt32());
        Assert.Equal(0, second.GetProperty("unlinkedCount").GetInt32());
        Assert.Equal(0, second.GetProperty("imageCount").GetInt32());

        JsonElement third = Row(all, seed.Third);
        Assert.Equal(JsonValueKind.Null, third.GetProperty("date").ValueKind);
        Assert.Equal(0, third.GetProperty("nameCount").GetInt32());

        // Sorting in both directions; missing values go last either way.
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=date", ct));
        Assert.Equal([seed.Second, seed.First, seed.Third], await IdsAsync(web, "sort=date&dir=desc", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=source", ct));
        Assert.Equal([seed.Third, seed.Second, seed.First], await IdsAsync(web, "sort=source&dir=desc", ct));
        Assert.Equal([seed.Second, seed.First, seed.Third], await IdsAsync(web, "sort=locator", ct));
        Assert.Equal([seed.Third, seed.Second, seed.First], await IdsAsync(web, "sort=names", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=names&dir=desc", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=unlinked&dir=desc", ct));
        Assert.Equal([seed.First, seed.Third, seed.Second], await IdsAsync(web, "sort=images&dir=desc", ct));
        Assert.Equal([seed.First, seed.Second, seed.Third], await IdsAsync(web, "sort=added&dir=asc", ct));

        // Text search matches source title, locator, or citation names.
        Assert.Equal([seed.First], await IdsAsync(web, "q=padre", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "q=12v", ct));
        Assert.Equal([seed.Second], await IdsAsync(web, "q=burial", ct));

        // Source and repository filters (any of / none of).
        Assert.Equal([seed.First], await IdsAsync(web, $"source={seed.BaptismSource}", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, $"source.not={seed.BaptismSource}", ct));
        Assert.Equal([seed.First], await IdsAsync(web, $"repository={seed.FamilySearch}", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, $"repository.not={seed.FamilySearch}", ct));

        // Date year filter.
        Assert.Equal([seed.First], await IdsAsync(web, "date=before:1900", ct));
        Assert.Equal([seed.Second], await IdsAsync(web, "date=between:1900-1910", ct));
        Assert.Equal([seed.Third], await IdsAsync(web, "date=unknown", ct));

        // Presence filters.
        Assert.Equal([seed.First], await IdsAsync(web, "unlinked=has", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, "unlinked=none", ct));
        Assert.Equal([seed.First], await IdsAsync(web, "images=has", ct));
        Assert.Equal([seed.Third, seed.Second], await IdsAsync(web, "images=none", ct));

        // Option endpoints: sources and repositories under other filters, narrowed by find.
        Assert.Equal(["Baptism register:1", "Burial register:1", "Civil notes:1"], await OptionsAsync(web, "sources", "", ct));
        Assert.Equal(["Burial register:1"], await OptionsAsync(web, "sources", "find=burial", ct));
        Assert.Equal(["FamilySearch:1"], await OptionsAsync(web, "repositories", "", ct));
        Assert.Equal(["FamilySearch:1"], await OptionsAsync(web, "repositories", $"repository={seed.ParishArchive}", ct));
        Assert.Empty(await OptionsAsync(web, "repositories", "find=parish", ct));

        // Paging.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/citations/list?pageSize=1&page=2", ct);
        Assert.Equal([seed.Second], Ids(page2));
        Assert.Equal(3, page2.GetProperty("total").GetInt32());
        Assert.Empty(await IdsAsync(web, "pageSize=2&page=3", ct));

        // Invalid parameters return 400.
        foreach (string bad in new[] { "sort=bad", "dir=up", "date=between:1900-1800", "unlinked=yes", "images=maybe", "source=not-a-guid", "pageSize=500", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/citations/list?{bad}", ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Masked_and_hidden_audiences_never_leak_living_people_through_names_counts_dates_or_sorts()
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

        // Add a living person Ana Reyes named in a new citation with a date (1995) and an image.
        Guid livingCitation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            ConclusionService conclusions = services.GetRequiredService<ConclusionService>();
            Guid ana = (await conclusions.CreateAsync(
                actor,
                new NewConclusion("person", new NewPerson("Ana Reyes", "female", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Reyes")])),
                ct)).Id;
            await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1995")), ct);

            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    livingCitation = await writes.CreateCitationAsync(seed.CivilSource, "p. 99", null, "1995-03-04", token);
                    await writes.CreateCitationNameAsync(livingCitation, 0, "Anita Reyes", null, ana, token);
                    await writes.CreateCitationNameAsync(livingCitation, 1, "Witness Maria", null, null, token);
                    await writes.CreateCitationImageAsync(livingCitation, null, "image/png", 123, new string('a', 64), "scan.png", "scan.png", token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        // Viewer with Masked (initial + surname, citationsInFull = false):
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("masked"), Audience("masked", givenName: "initial"), ct)).StatusCode);
        JsonElement masked = await WebTestClient.GetOkAsync(viewerWeb, "/api/citations/list", ct);
        JsonElement maskedRow = Row(masked, livingCitation);
        Assert.Equal(JsonValueKind.Null, maskedRow.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, maskedRow.GetProperty("imageCount").ValueKind);
        Assert.Equal(2, maskedRow.GetProperty("nameCount").GetInt32());
        Assert.Equal(1, maskedRow.GetProperty("unlinkedCount").GetInt32());
        Assert.Equal(["A. Reyes", "Witness Maria"], Names(maskedRow));

        // Masked citation does not match original name, matches masked name, matches date=unknown, and passes neither images=has nor images=none.
        Assert.Empty(await IdsAsync(viewerWeb, "q=anita", ct));
        Assert.Equal([livingCitation], await IdsAsync(viewerWeb, "q=a.%20reyes", ct));
        Assert.Contains(livingCitation, await IdsAsync(viewerWeb, "date=unknown", ct));
        Assert.DoesNotContain(livingCitation, await IdsAsync(viewerWeb, "date=after:1990", ct));
        Assert.DoesNotContain(livingCitation, await IdsAsync(viewerWeb, "images=has", ct));
        Assert.DoesNotContain(livingCitation, await IdsAsync(viewerWeb, "images=none", ct));
        // Sorts with the undated (last), not after 1905.
        List<Guid> byDateDesc = await IdsAsync(viewerWeb, "sort=date&dir=desc", ct);
        Assert.Equal(seed.Second, byDateDesc[0]);
        Assert.Equal(seed.First, byDateDesc[1]);

        // Visitor with Hidden: Ana is left out of names and nameCount completely, and date/imageCount stay withheld.
        await SetVisitorsAsync(adminWeb, Audience("hidden"), ct);
        JsonElement hidden = await WebTestClient.GetOkAsync(anonymous, "/api/citations/list", ct);
        JsonElement hiddenRow = Row(hidden, livingCitation);
        Assert.Equal(JsonValueKind.Null, hiddenRow.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, hiddenRow.GetProperty("imageCount").ValueKind);
        Assert.Equal(1, hiddenRow.GetProperty("nameCount").GetInt32());
        Assert.Equal(1, hiddenRow.GetProperty("unlinkedCount").GetInt32());
        Assert.Equal(["Witness Maria"], Names(hiddenRow));
        Assert.Empty(await IdsAsync(anonymous, "q=anita", ct));
        Assert.Empty(await IdsAsync(anonymous, "q=a.%20reyes", ct));
        // Sorting by names desc puts First (2 names) ahead of livingCitation (1 visible name).
        Assert.Equal(seed.First, (await IdsAsync(anonymous, "sort=names&dir=desc", ct))[0]);
    }

    private sealed record Seed(Guid BaptismSource, Guid BurialSource, Guid CivilSource, Guid FamilySearch, Guid ParishArchive, Guid First, Guid Second, Guid Third);

    private static async Task<Seed> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        ConclusionService conclusions = services.GetRequiredService<ConclusionService>();

        Guid al = (await conclusions.CreateAsync(
            actor,
            new NewConclusion("person", new NewPerson("Al Reyes", "male", [new NewNamePart("given", "Al"), new NewNamePart("paternal_surname", "Reyes")])),
            ct)).Id;
        await conclusions.CreateAsync(actor, new NewConclusion("fact", Fact: new NewFact("death", [new NewFactParticipant(al, "subject")], Date: "1950")), ct);

        Seed? seed = null;
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                Guid fs = await writes.CreateRepositoryAsync("FamilySearch", null, "https://familysearch.org", token);
                Guid parish = await writes.CreateRepositoryAsync("Parish Archive", null, null, token);

                Guid baptismSource = await writes.CreateSourceAsync("Baptism register", null, null, token);
                Guid holding = await writes.CreateHoldingAsync(baptismSource, fs, null, null, token);
                Guid burialSource = await writes.CreateSourceAsync("Burial register", null, "1905", token);
                Guid civilSource = await writes.CreateSourceAsync("Civil notes", null, null, token);

                Guid first = await writes.CreateCitationAsync(baptismSource, "f. 12v", null, "1880-05-01", token);
                await writes.CreateCitationHoldingAsync(first, holding, "film 1", null, token);
                await writes.CreateCitationNameAsync(first, 0, "Al Reyes", null, al, token);
                await writes.CreateCitationNameAsync(first, 1, "Padre Jose", null, null, token);
                await writes.CreateCitationImageAsync(first, null, "image/jpeg", 456, new string('b', 64), "page1.jpg", "page1.jpg", token);

                Guid second = await writes.CreateCitationAsync(burialSource, "entry 3", null, null, token);
                await writes.CreateCitationNameAsync(second, 0, "Al Reyes", null, al, token);

                Guid third = await writes.CreateCitationAsync(civilSource, null, null, null, token);

                seed = new Seed(baptismSource, burialSource, civilSource, fs, parish, first, second, third);
            },
            ct);
        return seed!;
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/citations/list?{query}", ct));

    private static async Task<List<string>> OptionsAsync(HttpClient web, string facet, string query, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/citations/list/{facet}?{query}", ct)).GetProperty("options").EnumerateArray()
            .Select(o => $"{o.GetProperty("untrusted").GetProperty("label").GetString()}:{o.GetProperty("count").GetInt32()}")];

    private static List<Guid> Ids(JsonElement list) =>
        [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);

    private static List<string> Names(JsonElement row) =>
        [.. row.GetProperty("untrusted").GetProperty("names").EnumerateArray().Select(n => n.GetString()!)];
}
