using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class PersonListTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_filters_sorts_counts_and_pages_what_an_editor_sees()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Tree tree = await SeedAsync(factory, editor, ct);

        // Newest first by default, with what each person's facts, citations and relationships say.
        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/persons/list", ct);
        Assert.Equal(4, all.GetProperty("total").GetInt32());
        Assert.Equal([tree.Di, tree.Cy, tree.Bo, tree.Al], Ids(all));
        JsonElement al = Row(all, tree.Al);
        Assert.Equal("Al Reyes", al.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Equal(1880, al.GetProperty("born").GetProperty("year").GetInt32());
        Assert.Equal("birth", al.GetProperty("born").GetProperty("fact").GetString());
        Assert.Equal(1950, al.GetProperty("died").GetProperty("year").GetInt32());
        Assert.Equal(1, al.GetProperty("citations").GetInt32());
        Assert.Equal(1, al.GetProperty("unsourcedFacts").GetInt32());
        Assert.Equal(0, al.GetProperty("parents").GetInt32());
        Assert.Equal("deceased", al.GetProperty("lifeStatus").GetProperty("status").GetString());
        JsonElement bo = Row(all, tree.Bo);
        Assert.Equal("baptism", bo.GetProperty("born").GetProperty("fact").GetString());
        Assert.Equal(1, bo.GetProperty("parents").GetInt32());
        Assert.Equal("burial", Row(all, tree.Di).GetProperty("died").GetProperty("fact").GetString());
        Assert.Equal(JsonValueKind.Null, Row(all, tree.Cy).GetProperty("born").ValueKind);

        // Each direction; people with no value go last either way, newest first among themselves.
        Assert.Equal([tree.Al, tree.Bo, tree.Di, tree.Cy], await IdsAsync(web, "sort=born", ct));
        Assert.Equal([tree.Bo, tree.Al, tree.Di, tree.Cy], await IdsAsync(web, "sort=born&dir=desc", ct));
        Assert.Equal([tree.Cy, tree.Di, tree.Al, tree.Bo], await IdsAsync(web, "sort=name", ct));
        Assert.Equal([tree.Bo, tree.Al, tree.Di, tree.Cy], await IdsAsync(web, "sort=name&dir=desc", ct));
        Assert.Equal([tree.Al, tree.Bo, tree.Cy, tree.Di], await IdsAsync(web, "sort=added&dir=asc", ct));

        // Years: before and after leave the year out, between keeps both ends, unknown keeps those with none.
        Assert.Equal([tree.Al], await IdsAsync(web, "born=before:1885", ct));
        Assert.Equal([tree.Bo], await IdsAsync(web, "born=between:1885-1890", ct));
        Assert.Equal([tree.Di, tree.Cy], await IdsAsync(web, "born=unknown", ct));
        Assert.Equal([tree.Al], await IdsAsync(web, "died=after:1900", ct));

        // Surnames to keep and to leave out, however they are cased or accented.
        Assert.Equal([tree.Bo, tree.Al], await IdsAsync(web, "surname=reyes", ct));
        Assert.Equal([tree.Di, tree.Cy], await IdsAsync(web, "surname.not=Réyes", ct));
        Assert.Equal([tree.Di, tree.Cy, tree.Bo, tree.Al], await IdsAsync(web, "surname=Reyes&surname=Cruz", ct));

        // Has and none.
        Assert.Equal([tree.Bo], await IdsAsync(web, "parents=has", ct));
        Assert.Equal([tree.Al], await IdsAsync(web, "citations=has", ct));
        Assert.Equal([tree.Cy], await IdsAsync(web, "unsourced=none", ct));

        // Filters narrow each other; the values of one widen it, and its counts leave it out.
        JsonElement men = await WebTestClient.GetOkAsync(web, "/api/persons/list?sex=male&status=deceased", ct);
        Assert.Equal([tree.Di, tree.Al], Ids(men));
        JsonElement sexCounts = men.GetProperty("facets").GetProperty("sex");
        Assert.Equal(2, sexCounts.GetProperty("male").GetInt32());
        Assert.Equal(1, sexCounts.GetProperty("female").GetInt32());
        Assert.Equal(0, sexCounts.GetProperty("unknown").GetInt32());
        JsonElement statusCounts = men.GetProperty("facets").GetProperty("status");
        Assert.Equal(2, statusCounts.GetProperty("deceased").GetInt32());
        Assert.Equal(0, statusCounts.GetProperty("living").GetInt32());
        Assert.Equal(0, statusCounts.GetProperty("unknown").GetInt32());

        // Cy, with no dates, is neither living nor deceased: filtered and counted apart, and last in either direction.
        JsonElement unknown = await WebTestClient.GetOkAsync(web, "/api/persons/list?status=unknown", ct);
        Assert.Equal([tree.Cy], Ids(unknown));
        Assert.Equal("unknown", Row(unknown, tree.Cy).GetProperty("lifeStatus").GetProperty("status").GetString());
        Assert.Equal(1, unknown.GetProperty("facets").GetProperty("status").GetProperty("unknown").GetInt32());
        Assert.Equal(3, unknown.GetProperty("facets").GetProperty("status").GetProperty("deceased").GetInt32());
        Assert.Equal([], await IdsAsync(web, "status=living", ct));
        Assert.Equal([tree.Di, tree.Cy, tree.Al], await IdsAsync(web, "status=unknown,deceased&sex=male,unknown", ct));
        Assert.Equal([tree.Di, tree.Bo, tree.Al, tree.Cy], await IdsAsync(web, "sort=status", ct));
        Assert.Equal([tree.Di, tree.Bo, tree.Al, tree.Cy], await IdsAsync(web, "sort=status&dir=desc", ct));
        Assert.Equal([tree.Di, tree.Cy], await IdsAsync(web, "sex=male,unknown&citations=none", ct));

        // The name search finds people by their names and by the citation names linked to them, and says how.
        Assert.Equal([tree.Bo, tree.Al], await IdsAsync(web, "q=reyes", ct));
        JsonElement alfonso = await WebTestClient.GetOkAsync(web, "/api/persons/list?q=alfonso", ct);
        JsonElement alfonsoText = Assert.Single(alfonso.GetProperty("results").EnumerateArray()).GetProperty("untrusted");
        Assert.Equal("Alfonso Reyes", alfonsoText.GetProperty("writtenAs").GetString());
        Assert.Equal("Burial register", alfonsoText.GetProperty("writtenInSourceTitle").GetString());

        // Pages; a page past the end is empty.
        JsonElement second = await WebTestClient.GetOkAsync(web, "/api/persons/list?pageSize=1&page=2", ct);
        Assert.Equal([tree.Cy], Ids(second));
        Assert.Equal(4, second.GetProperty("total").GetInt32());
        Assert.Empty(await IdsAsync(web, "pageSize=2&page=3", ct));

        // The surnames to pick from: most common first, then alphabetically, each person once, under every other filter,
        // narrowed by find however it is cased or accented.
        Assert.Equal(["Cruz:2", "Reyes:2"], await SurnamesAsync(web, "", ct));
        Assert.Equal(["Reyes:2", "Cruz:1"], await SurnamesAsync(web, "sex=male,female&surname=Cruz", ct));
        Assert.Equal(["Reyes:2"], await SurnamesAsync(web, "find=RÉY", ct));

        foreach (string bad in new[] { "sort=age", "dir=up", "born=between:1900-1800", "born=1900", "parents=yes", "sex=man", "pageSize=500", "page=0" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/persons/list?{bad}", ct)).StatusCode);
        }
    }

    [Fact]
    public async Task A_masked_audience_filters_and_sorts_only_on_what_it_sees_and_never_on_life_status()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Tree tree = await SeedAsync(factory, editor, ct);

        // Ana is living, born in 1990 to Al by an uncited birth, a daughter of Al, named in a citation as "Anita Reyes", and also known as "Ana Santos".
        Guid ana;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            ana = await PersonAsync(creates, actor, "Ana", "Reyes", "female", ct);
            Guid anaBirth = (await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(ana, "child")], Date: "1990"), ct)).FactId;
            // Al takes part in her birth as its parent, as facts written before parents became relationships do.
            await new TestDb(connectionString).ExecuteAsync(
                """
                INSERT INTO "FactParticipants" ("Id", "FactId", "PersonId", "Role", "Version", "CreatedAt")
                VALUES (gen_random_uuid(), @fact, @person, 'parent', 1, now())
                """,
                ct,
                ("fact", anaBirth),
                ("person", tree.Al));
            await creates.RelationshipAsync(actor, new NewRelationship(tree.Al, ana), ct);
            await services.GetRequiredService<PersonEditService>().AddNameAsync(
                actor, ana, new NewPersonName("Ana Santos", [new NewNamePart("given", "Ana"), new NewNamePart("paternal_surname", "Santos")]), ct);
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Baptism register", null, null, token);
                    Guid citation = await writes.CreateCitationAsync(source, new CitationValues("p. 4", null, null, null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Anita Reyes", null, null, ana, token);
                },
                ct);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked", givenName: "initial"), ct);

        // She shows by her masked name with nothing drawn from her facts or citations, and no one's life status shows.
        JsonElement all = await WebTestClient.GetOkAsync(anonymous, "/api/persons/list", ct);
        Assert.Equal(5, all.GetProperty("total").GetInt32());
        JsonElement shown = Row(all, ana);
        Assert.Equal("A. Reyes", shown.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        foreach (string withheld in new[] { "born", "citations", "unsourcedFacts" })
        {
            Assert.Equal(JsonValueKind.Null, shown.GetProperty(withheld).ValueKind);
        }

        Assert.Equal(1, shown.GetProperty("parents").GetInt32());
        // Her birth is not shown, so it is not among Al's unsourced facts either: only his death is.
        Assert.Equal(1, Row(all, tree.Al).GetProperty("unsourcedFacts").GetInt32());
        Assert.Equal(1, (await IdsAsync(anonymous, "unsourced=has", ct)).Count(id => id == tree.Al));
        Assert.All(all.GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("lifeStatus").ValueKind));
        Assert.Equal(JsonValueKind.Null, all.GetProperty("facets").GetProperty("status").ValueKind);

        // Filters see her birth year as unknown, she sorts with the undated, and she is found only by the name shown.
        Assert.Contains(ana, await IdsAsync(anonymous, "born=unknown", ct));
        Assert.DoesNotContain(ana, await IdsAsync(anonymous, "born=after:1985", ct));
        Assert.Equal(ana, (await IdsAsync(anonymous, "sort=born&dir=desc", ct))[2]);
        // By name, she sorts by her masked name among the names in full: "cruz, c" (Cy), "cruz, di", "reyes, a", "reyes, al".
        Assert.Equal([tree.Cy, tree.Di, ana, tree.Al, tree.Bo], await IdsAsync(anonymous, "sort=name", ct));
        Assert.Equal([tree.Bo, tree.Al, ana, tree.Di, tree.Cy], await IdsAsync(anonymous, "sort=name&dir=desc", ct));
        Assert.DoesNotContain(ana, await IdsAsync(anonymous, "citations=has", ct));
        Assert.DoesNotContain(ana, await IdsAsync(anonymous, "citations=none", ct));
        Assert.Empty(await IdsAsync(anonymous, "q=anita", ct));
        Assert.Empty(await IdsAsync(anonymous, "q=ana", ct));
        Assert.Contains(ana, await IdsAsync(anonymous, "q=a.%20reyes", ct));
        Assert.Contains(ana, await IdsAsync(anonymous, "surname=Reyes", ct));
        Assert.Equal(["Reyes:3", "Cruz:2"], await SurnamesAsync(anonymous, "", ct));
        // Her other name is never shown, so its surname neither finds her nor is offered.
        Assert.DoesNotContain(ana, await IdsAsync(anonymous, "surname=Santos", ct));
        Assert.Contains(ana, await IdsAsync(anonymous, "surname.not=Santos", ct));
        Assert.Empty(await SurnamesAsync(anonymous, "find=santos", ct));

        // Life status is neither a filter nor an order for this audience.
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync("/api/persons/list?status=living", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.GetAsync("/api/persons/list?sort=status", ct)).StatusCode);

        // With her surname hidden, no surname filter finds her.
        await SetVisitorsAsync(adminWeb, Audience("masked", surname: "hidden"), ct);
        Assert.DoesNotContain(ana, await IdsAsync(anonymous, "surname=Reyes", ct));
        Assert.Contains(ana, await IdsAsync(anonymous, "surname.not=Reyes", ct));
        Assert.Equal(["Reyes:2", "Cruz:1"], await SurnamesAsync(anonymous, "", ct));

        // Hidden, the living are not listed or counted: Ana, and Cy, who has no dates.
        await SetVisitorsAsync(adminWeb, Audience("hidden"), ct);
        JsonElement hidden = await WebTestClient.GetOkAsync(anonymous, "/api/persons/list", ct);
        Assert.Equal([tree.Di, tree.Bo, tree.Al], Ids(hidden));
        Assert.Equal(3, hidden.GetProperty("total").GetInt32());
        Assert.Equal(["Reyes:2", "Cruz:1"], await SurnamesAsync(anonymous, "", ct));
    }

    [Fact]
    public async Task The_list_names_each_photo_an_audience_may_see()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Tree tree = await SeedAsync(factory, editor, ct);

        // Al died in 1950 and Cy, with no dates, counts as living; each has a photo, and Bo has none.
        string alKey = new('a', 64), cyKey = new('c', 64);
        foreach ((Guid person, string key) in new[] { (tree.Al, alKey), (tree.Cy, cyKey) })
        {
            await new TestDb(connectionString).ExecuteAsync(
                """
                UPDATE "Persons" SET "PhotoKey" = @key, "PhotoFrameLeft" = 0, "PhotoFrameTop" = 0, "PhotoFrameWidth" = 1, "PhotoFrameHeight" = 1
                WHERE "Id" = @person
                """,
                ct,
                ("key", key),
                ("person", person));
        }

        string? PhotoKey(JsonElement list, Guid id) => Row(list, id).GetProperty("photoKey").GetString();

        JsonElement edited = await WebTestClient.GetOkAsync(editorWeb, "/api/persons/list", ct);
        Assert.Equal(alKey, PhotoKey(edited, tree.Al));
        Assert.Equal(cyKey, PhotoKey(edited, tree.Cy));
        Assert.Null(PhotoKey(edited, tree.Bo));

        // A masked audience sees a living person's photo only with Photo on; the dead are shown in full.
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);
        JsonElement withheld = await WebTestClient.GetOkAsync(anonymous, "/api/persons/list", ct);
        Assert.Equal(alKey, PhotoKey(withheld, tree.Al));
        Assert.Null(PhotoKey(withheld, tree.Cy));

        await SetVisitorsAsync(adminWeb, Audience("masked", photo: true), ct);
        JsonElement shown = await WebTestClient.GetOkAsync(anonymous, "/api/persons/list", ct);
        Assert.Equal(cyKey, PhotoKey(shown, tree.Cy));
    }

    [Fact]
    public async Task Tree_boxes_name_each_photo_an_audience_may_see()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Tree tree = await SeedAsync(factory, editor, ct);

        // Cy, who counts as living, is Al's child too; Al and Cy each have a photo.
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await new TestCreates(scope.ServiceProvider).RelationshipAsync(
                new Actor(editor.Id, editor.UserName!, "test"),
                new NewRelationship(tree.Al, tree.Cy),
                ct);
        }

        string alKey = new('a', 64), cyKey = new('c', 64);
        foreach ((Guid person, string key) in new[] { (tree.Al, alKey), (tree.Cy, cyKey) })
        {
            await new TestDb(connectionString).ExecuteAsync(
                """
                UPDATE "Persons" SET "PhotoKey" = @key, "PhotoFrameLeft" = 0, "PhotoFrameTop" = 0, "PhotoFrameWidth" = 1, "PhotoFrameHeight" = 1
                WHERE "Id" = @person
                """,
                ct,
                ("key", key),
                ("person", person));
        }

        // Cy's pedigree holds Cy and Al; Al's descendants hold Al, Bo and Cy. Each box's photo key, by person.
        async Task<Dictionary<Guid, string?>> KeysAsync(HttpClient web)
        {
            Dictionary<Guid, string?> keys = [];
            JsonElement pedigree = await WebTestClient.GetOkAsync(web, $"/api/persons/{tree.Cy}/pedigree", ct);
            foreach (JsonElement slot in pedigree.GetProperty("slots").EnumerateArray())
            {
                keys[slot.GetProperty("personId").GetGuid()] = slot.GetProperty("photoKey").GetString();
            }

            JsonElement descendants = await WebTestClient.GetOkAsync(web, $"/api/persons/{tree.Al}/descendants", ct);
            JsonElement root = descendants.GetProperty("root");
            Assert.Equal(keys[tree.Al], root.GetProperty("person").GetProperty("photoKey").GetString());
            foreach (JsonElement child in root.GetProperty("families").EnumerateArray().SelectMany(f => f.GetProperty("children").EnumerateArray()))
            {
                JsonElement person = child.GetProperty("person");
                Guid id = person.GetProperty("personId").GetGuid();
                string? key = person.GetProperty("photoKey").GetString();
                Assert.True(!keys.TryGetValue(id, out string? seen) || seen == key, "Both reads give a person the same photo.");
                keys[id] = key;
            }

            return keys;
        }

        Dictionary<Guid, string?> edited = await KeysAsync(editorWeb);
        Assert.Equal(alKey, edited[tree.Al]);
        Assert.Equal(cyKey, edited[tree.Cy]);
        Assert.Null(edited[tree.Bo]);

        // A masked audience sees a living person's photo only with Photo on; the dead are shown in full.
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);
        Dictionary<Guid, string?> withheld = await KeysAsync(anonymous);
        Assert.Equal(alKey, withheld[tree.Al]);
        Assert.Null(withheld[tree.Cy]);

        await SetVisitorsAsync(adminWeb, Audience("masked", photo: true), ct);
        Assert.Equal(cyKey, (await KeysAsync(anonymous))[tree.Cy]);
    }

    private sealed record Tree(Guid Al, Guid Bo, Guid Cy, Guid Di);

    // Al Reyes (born 1880, died 1950, his birth cited by a citation naming him "Alfonso Reyes"); his daughter Bo Reyes
    // (baptised 1890); Cy Cruz (sex unknown, no facts); Di Cruz (buried 1900). Created in that order.
    private static async Task<Tree> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        TestCreates creates = new(services);

        Guid al = await PersonAsync(creates, actor, "Al", "Reyes", "male", ct);
        Guid alBirth = (await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(al, "child")], Date: "1880"), ct)).FactId;
        await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(al, "subject")], Date: "1950"), ct);
        Guid bo = await PersonAsync(creates, actor, "Bo", "Reyes", "female", ct);
        await creates.FactAsync(actor, new NewFact("baptism", [new NewFactParticipant(bo, "child")], Date: "1890"), ct);
        await creates.RelationshipAsync(actor, new NewRelationship(al, bo), ct);
        Guid cy = await PersonAsync(creates, actor, "Cy", "Cruz", "unknown", ct);
        Guid di = await PersonAsync(creates, actor, "Di", "Cruz", "male", ct);
        await creates.FactAsync(actor, new NewFact("burial", [new NewFactParticipant(di, "subject")], Date: "1900"), ct);

        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                Guid source = await writes.CreateSourceAsync("Burial register", null, null, token);
                Guid citation = await writes.CreateCitationAsync(source, new CitationValues("p. 1", null, null, null), token);
                await writes.CreateCitationNameAsync(citation, 0, "Alfonso Reyes", null, null, al, token);
                await writes.CreateCitationLinkAsync(citation, 0, alBirth, null, false, token);
            },
            ct);
        return new Tree(al, bo, cy, di);
    }

    private static async Task<Guid> PersonAsync(TestCreates creates, Actor actor, string given, string surname, string sex, CancellationToken ct) =>
        (await creates.PersonAsync(
            actor,
            new NewPerson($"{given} {surname}", sex, [new NewNamePart("given", given), new NewNamePart("paternal_surname", surname)]),
            ct)).PersonId;

    private static async Task<List<Guid>> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/persons/list?{query}", ct));

    private static async Task<List<string>> SurnamesAsync(HttpClient web, string query, CancellationToken ct) =>
        [.. (await WebTestClient.GetOkAsync(web, $"/api/persons/list/surnames?{query}", ct)).GetProperty("surnames").EnumerateArray()
            .Select(s => $"{s.GetProperty("untrusted").GetProperty("surname").GetString()}:{s.GetProperty("count").GetInt32()}")];

    private static List<Guid> Ids(JsonElement list) => [.. list.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("id").GetGuid())];

    private static JsonElement Row(JsonElement list, Guid id) =>
        list.GetProperty("results").EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == id);
}
