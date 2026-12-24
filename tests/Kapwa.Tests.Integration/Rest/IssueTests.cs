using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Services;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Rest;

public class IssueTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_list_reports_each_data_problem_and_nothing_that_is_possible()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        TestCreates creates = new(scope.ServiceProvider);
        Actor actor = new(editor.Id, editor.UserName!, "test");

        async Task<Guid> PersonAsync(string name, string sex = "unknown") =>
            (await creates.PersonAsync(actor, new NewPerson(name, sex), ct)).PersonId;

        async Task<Guid> FactAsync(Guid person, string type, string? date) =>
            (await creates.FactAsync(
                actor, new NewFact(type, [new NewFactParticipant(person, type is "birth" or "baptism" ? "child" : "subject")], Date: date), ct)).FactId;

        Task ParentAsync(Guid parent, Guid child, string? type = null, string? status = null) =>
            creates.RelationshipAsync(actor, new NewRelationship(parent, child, type, status), ct);

        // A baptism before the birth, and one that a birth in the same year or about then allows.
        Guid pedro = await PersonAsync("Pedro Reyes");
        Guid pedroBirth = await FactAsync(pedro, "birth", "1892");
        await FactAsync(pedro, "baptism", "1890");
        Guid sameYear = await PersonAsync("Ana Sameyear");
        await FactAsync(sameYear, "birth", "1890");
        await FactAsync(sameYear, "baptism", "1890");
        Guid about = await PersonAsync("Ana About");
        await FactAsync(about, "birth", "abt 1890");
        await FactAsync(about, "baptism", "1885");

        // Two accounts of a birth: only a fact that contradicts both is reported.
        Guid twice = await PersonAsync("Ana Twiceborn");
        await FactAsync(twice, "birth", "1890");
        await FactAsync(twice, "birth", "1900");
        await FactAsync(twice, "residence", "1895");

        // A residence after the death, beside a burial after it and an undated fact.
        Guid juan = await PersonAsync("Juan Cruz");
        await FactAsync(juan, "death", "1899");
        await FactAsync(juan, "residence", "1901");
        await FactAsync(juan, "burial", "1901");
        await FactAsync(juan, "occupation", null);

        // A death before the birth is one problem, on the death.
        Guid backwards = await PersonAsync("Berto Backwards");
        await FactAsync(backwards, "birth", "1890");
        await FactAsync(backwards, "death", "1880");

        // A parent born after the child, beside a younger step-parent and a younger parent already disproven.
        Guid youngFather = await PersonAsync("Jose Young", "male");
        await FactAsync(youngFather, "birth", "1890");
        Guid elder = await PersonAsync("Elder Child");
        await FactAsync(elder, "birth", "1885");
        await ParentAsync(youngFather, elder);
        Guid stepFather = await PersonAsync("Simon Step", "male");
        await FactAsync(stepFather, "birth", "1890");
        Guid stepChild = await PersonAsync("Stella Step");
        await FactAsync(stepChild, "birth", "1885");
        await ParentAsync(stepFather, stepChild, "step");
        await ParentAsync(stepFather, elder, status: "disproven");

        // Born more than a year after the father's death, beside eleven months after it.
        Guid father = await PersonAsync("Felipe Father", "male");
        await FactAsync(father, "death", "1 Jan 1900");
        Guid late = await PersonAsync("Lorenzo Late");
        await FactAsync(late, "birth", "1905");
        await ParentAsync(father, late);
        Guid posthumous = await PersonAsync("Pablo Posthumous");
        await FactAsync(posthumous, "birth", "1 Dec 1900");
        await ParentAsync(father, posthumous);

        // Born the day after the mother's death, beside the day of it.
        Guid mother = await PersonAsync("Maria Mother", "female");
        await FactAsync(mother, "death", "10 Mar 1900");
        Guid dayAfter = await PersonAsync("Dolores Dayafter");
        await FactAsync(dayAfter, "birth", "11 Mar 1900");
        await ParentAsync(mother, dayAfter);
        Guid sameDay = await PersonAsync("Sergio Sameday");
        await FactAsync(sameDay, "birth", "10 Mar 1900");
        await ParentAsync(mother, sameDay);

        // The same parent and child twice, beside a second relationship that is disproven.
        Guid parent = await PersonAsync("Carmen Parent");
        Guid doubled = await PersonAsync("Dario Doubled");
        await ParentAsync(parent, doubled);
        await ParentAsync(parent, doubled, "adopted");
        Guid single = await PersonAsync("Sofia Single");
        await ParentAsync(parent, single);
        await ParentAsync(parent, single, status: "disproven");

        async Task<JsonElement> ListAsync(string query = "")
        {
            await factory.CheckIssuesAsync(ct);
            return await WebTestClient.GetOkAsync(web, $"/api/issues?{query}", ct);
        }

        static (string Kind, Guid Record, string? Date, string? OtherDate)[] Rows(JsonElement list) =>
        [
            .. list.GetProperty("results").EnumerateArray().Select(i => (
                i.GetProperty("kind").GetString()!,
                i.GetProperty("record").GetProperty("id").GetGuid(),
                i.GetProperty("date").GetString(),
                i.GetProperty("otherDate").GetString())),
        ];

        // By kind, then by the record's title.
        (string, Guid, string?, string?)[] expected =
        [
            ("fact_before_birth", backwards, "1880", "1890"),
            ("fact_before_birth", pedro, "1890", "1892"),
            ("fact_after_death", juan, "1901", "1899"),
            ("parent_not_older", elder, "1890", "1885"),
            ("born_after_parent_death", dayAfter, "11 Mar 1900", "10 Mar 1900"),
            ("born_after_parent_death", late, "1905", "1 Jan 1900"),
            ("duplicate_relationship", doubled, null, null),
        ];
        JsonElement all = await ListAsync();
        Assert.Equal(expected, Rows(all));
        Assert.Equal(7, all.GetProperty("total").GetInt32());
        Assert.Equal(1, all.GetProperty("page").GetInt32());
        Assert.Equal(50, all.GetProperty("pageSize").GetInt32());

        JsonElement baptism = all.GetProperty("results")[1];
        Assert.Equal("data", baptism.GetProperty("category").GetString());
        Assert.Equal(JsonValueKind.Null, baptism.GetProperty("detail").ValueKind);
        Assert.Equal("person", baptism.GetProperty("record").GetProperty("type").GetString());
        Assert.Equal("baptism", baptism.GetProperty("factType").GetString());
        Assert.False(baptism.GetProperty("canMakePrivate").GetBoolean());
        Assert.Empty(baptism.GetProperty("personIds").EnumerateArray());
        Assert.Equal("Pedro Reyes", baptism.GetProperty("untrusted").GetProperty("record").GetString());

        JsonElement young = all.GetProperty("results")[3];
        Assert.Equal([youngFather], young.GetProperty("personIds").EnumerateArray().Select(i => i.GetGuid()));
        Assert.Equal(["Jose Young"], young.GetProperty("untrusted").GetProperty("people").EnumerateArray().Select(i => i.GetString()));

        Assert.Equal(7, all.GetProperty("results").EnumerateArray().Select(i => i.GetProperty("key").GetString()).Distinct().Count());

        // Searching the record's title and the people's names, filtering by kind and paging.
        Assert.Equal([expected[1]], Rows(await ListAsync("q=PEDRO")));
        Assert.Equal([expected[3]], Rows(await ListAsync("q=jose+young")));
        Assert.Equal([expected[2], expected[6]], Rows(await ListAsync("kind=duplicate_relationship,fact_after_death")));
        JsonElement second = await ListAsync("pageSize=2&page=2");
        Assert.Equal(expected[2..4], Rows(second));
        Assert.Equal(7, second.GetProperty("total").GetInt32());
        Assert.Equal(0, (await ListAsync("state=dismissed")).GetProperty("total").GetInt32());

        foreach (string bad in new[] { "category=bad", "kind=bad", "state=closed", "page=0", "pageSize=201" })
        {
            HttpResponseMessage refused = await web.GetAsync($"/api/issues?{bad}", ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        // Once the wrong date is put right, the next read has no such issue.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(
                web, HttpMethod.Put, $"/api/facts/{pedroBirth}", new { value = (string?)null, date = "1890", placeId = (Guid?)null }, ct)).StatusCode);
        Assert.Equal(expected.Where(e => e.Item2 != pedro), Rows(await ListAsync()));
    }

    [Fact]
    public async Task The_list_reports_what_leads_to_a_living_person_while_an_audience_is_masked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        async Task SetLivingAsync(object visitors, object viewers) =>
            Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, visitors, viewers, ct)).StatusCode);
        await SetLivingAsync(Audience("masked"), Audience("visible"));

        Task<JsonElement> EditAsync(string tool, string arguments) => McpTestClient.CallOkAsync(mcp, tool, arguments, ct);

        // Ana was born lately and Ben has no dates, so both are living; Carlos is dead.
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        Guid anaBirth = await McpTestClient.AddFactAsync(mcp, "birth", "child", ana, "1990", ct);
        Guid ben = await McpTestClient.CreatePersonAsync(mcp, "Ben Santos", ct);
        Guid carlos = await McpTestClient.CreatePersonAsync(mcp, "Carlos Lim", ct);
        Guid carlosDeath = await McpTestClient.AddFactAsync(mcp, "death", "subject", carlos, "1900", ct);

        async Task<Guid> LoadAsync(string title, Guid? named = null, bool isPrivate = false, bool privateSource = false) =>
            (await EditAsync(
                "add_citation",
                $$$"""
                {
                  "source": {"title": "{{{title}}}", "isPrivate": {{{(privateSource ? "true" : "false")}}}},
                  "citation": {"locator": "folio 1", "isPrivate": {{{(isPrivate ? "true" : "false")}}}},
                  "names": [{{{(named is null ? "" : $$$"""{"ref": "a", "personId": "{{{named}}}"}""")}}}]
                }
                """)).GetProperty("citationId").GetGuid();

        async Task BackAsync(Guid citation, string kind, object body) =>
            Assert.True((await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/citations/{citation}/{kind}", body, ct)).IsSuccessStatusCode);

        async Task PhotoAsync(Guid person, string sourceTitle) =>
            Assert.Equal(
                HttpStatusCode.OK,
                (await TestMedia.PhotoFormAsync(
                    web, person, TestImages.Jpeg(512, 512), null, null, (0.1, 0.2, 0.375, 0.5), ct,
                    original: TestImages.Jpeg(600, 500), sourceTitle: sourceTitle)).StatusCode);

        Task<JsonElement> MemoAsync(string title, string link, bool isPrivate = false) =>
            EditAsync("create_memo", $$$"""{"title": "{{{title}}}", "isPrivate": {{{(isPrivate ? "true" : "false")}}}, "links": [{{{{link}}}}]}""");

        // One of each thing that leads to the living.
        Guid naming = await LoadAsync("Alpha register", ana);
        Guid backing = await LoadAsync("Beta register");
        await BackAsync(backing, "facts", new { factId = anaBirth });
        Guid tying = await LoadAsync("Gamma register");
        await BackAsync(tying, "relationships", new { fromPersonId = ben, toPersonId = carlos });
        await MemoAsync("First memo", $"\"factId\": \"{anaBirth}\"");
        await MemoAsync("Second memo", $"\"citationId\": \"{naming}\"");
        await PhotoAsync(ben, "Family album");

        // The same about the dead, and private records about the living.
        await LoadAsync("Delta register", carlos);
        Guid backingDead = await LoadAsync("Epsilon register");
        await BackAsync(backingDead, "facts", new { factId = carlosDeath });
        await MemoAsync("Third memo", $"\"factId\": \"{carlosDeath}\"");
        await MemoAsync("Fourth memo", $"\"citationId\": \"{backingDead}\"");
        await PhotoAsync(carlos, "Old album");
        await LoadAsync("Zeta register", ana, isPrivate: true);
        await LoadAsync("Eta register", ana, privateSource: true);
        await MemoAsync("Fifth memo", $"\"personId\": \"{ana}\"", isPrivate: true);

        string[] expected =
        [
            "citation_about_living | names | citation | Alpha register | Ana Cruz",
            "citation_about_living | backs | citation | Beta register | Ana Cruz",
            "citation_about_living | backs | citation | Gamma register | Ben Santos",
            "memo_about_living |  | memo | First memo | Ana Cruz",
            "memo_about_living |  | memo | Second memo | Ana Cruz",
            "photo_original |  | source | Family album | Ben Santos",
        ];
        JsonElement[] issues = await IssuesAsync(factory, web, ct);
        Assert.Equal(expected, issues.Select(Row));
        Assert.All(issues, i => Assert.Equal("privacy", i.GetProperty("category").GetString()));
        Assert.All(issues, i => Assert.True(i.GetProperty("canMakePrivate").GetBoolean()));
        Assert.Equal(naming, issues[0].GetProperty("record").GetProperty("id").GetGuid());
        Assert.Equal("folio 1", issues[0].GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal([ana], issues[0].GetProperty("personIds").EnumerateArray().Select(p => p.GetGuid()));
        Assert.Equal(JsonValueKind.Null, issues[3].GetProperty("untrusted").GetProperty("locator").ValueKind);

        // Nothing but the source files switch lets a masked audience open the original of a photo.
        await SetLivingAsync(Audience("masked", sourceFiles: false), Audience("visible"));
        Assert.Equal(expected[..5], (await IssuesAsync(factory, web, ct)).Select(Row));

        // Memos no masked audience reads are not listed, though an audience that sees everyone in full reads them.
        await SetLivingAsync(Audience("masked", memos: false), Audience("visible"));
        Assert.Equal([.. expected[..3], expected[5]], (await IssuesAsync(factory, web, ct)).Select(Row));
        await SetLivingAsync(Audience("masked"), Audience("visible"));

        // A private citation has no issue, while the memo that links to it still shows its own text.
        await EditAsync("update_citation", $$$"""{"citationId": "{{{naming}}}", "isPrivate": true}""");
        Assert.Equal(expected[1..], (await IssuesAsync(factory, web, ct)).Select(Row));

        await SetLivingAsync(Audience("visible"), Audience("visible"));
        Assert.Empty(await IssuesAsync(factory, web, ct));

        await SetLivingAsync(Audience("visible"), Audience("masked"));
        Assert.Equal(expected[1..], (await IssuesAsync(factory, web, ct)).Select(Row));
    }

    [Fact]
    public async Task An_issue_names_each_record_involved()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(adminWeb, Audience("masked"), Audience("visible"), ct)).StatusCode);

        Task<JsonElement> EditAsync(string tool, string arguments) => McpTestClient.CallOkAsync(mcp, tool, arguments, ct);
        Task<Guid> PersonAsync(string name) => McpTestClient.CreatePersonAsync(mcp, name, ct);
        Task<Guid> FactAsync(Guid person, string type, string date) =>
            McpTestClient.AddFactAsync(mcp, type, type is "birth" or "baptism" ? "child" : "subject", person, date, ct);

        async Task<Guid> RelateAsync(Guid parent, Guid child, string type = "birth") =>
            (await EditAsync(
                "create_relationship",
                $$$"""{"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}", "relationshipType": "{{{type}}}"}"""))
                .GetProperty("relationshipId").GetGuid();

        // A baptism before the earlier of two births.
        Guid pedro = await PersonAsync("Pedro Reyes");
        Guid pedroBirth = await FactAsync(pedro, "birth", "1892");
        await FactAsync(pedro, "birth", "1900");
        Guid pedroBaptism = await FactAsync(pedro, "baptism", "1890");

        // A father born after his child, and a child born after their mother's death.
        Guid jose = await PersonAsync("Jose Young");
        Guid joseBirth = await FactAsync(jose, "birth", "1890");
        Guid elder = await PersonAsync("Elder Child");
        Guid elderBirth = await FactAsync(elder, "birth", "1885");
        Guid young = await RelateAsync(jose, elder);
        Guid maria = await PersonAsync("Maria Mother");
        await EditAsync("update_person", $$$"""{"personId": "{{{maria}}}", "sex": "female"}""");
        Guid mariaDeath = await FactAsync(maria, "death", "1900");
        Guid late = await PersonAsync("Lorenzo Late");
        Guid lateBirth = await FactAsync(late, "birth", "1905");
        Guid posthumous = await RelateAsync(maria, late);

        // The same parent and child twice.
        Guid carmen = await PersonAsync("Carmen Parent");
        Guid dario = await PersonAsync("Dario Doubled");
        Guid[] doubled = [await RelateAsync(carmen, dario), await RelateAsync(carmen, dario, "adopted")];

        // Ana is living and Carlos is dead.
        Guid ana = await PersonAsync("Ana Cruz");
        Guid anaBirth = await FactAsync(ana, "birth", "1990");
        Guid carlos = await PersonAsync("Carlos Lim");
        Guid carlosBirth = await FactAsync(carlos, "birth", "1850");
        Guid carlosDeath = await FactAsync(carlos, "death", "1900");
        await EditAsync("update_fact", $$$"""{"factId": "{{{carlosDeath}}}", "notes": "Told by Ana Cruz."}""");

        async Task<Guid> LoadAsync(string title, string names = "") =>
            (await EditAsync(
                "add_citation",
                $$$"""{"source": {"title": "{{{title}}}"}, "citation": {"locator": "folio 1"}, "names": [{{{names}}}]}"""))
                .GetProperty("citationId").GetGuid();

        Guid naming = await LoadAsync("Alpha register", $$$"""{"ref": "a", "personId": "{{{ana}}}"}""");
        Guid backing = await LoadAsync("Beta register");
        async Task BackAsync(string kind, object body) =>
            Assert.True((await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/citations/{backing}/{kind}", body, ct)).IsSuccessStatusCode);

        await BackAsync("facts", new { factId = anaBirth });
        await BackAsync("facts", new { factId = carlosBirth });
        Guid step = await RelateAsync(ana, carlos, "step");
        await BackAsync("relationships", new { fromPersonId = ana, toPersonId = carlos });
        Guid friendship = (await EditAsync(
            "create_association",
            $$$"""{"fromPersonId": "{{{carlos}}}", "toPersonId": "{{{ana}}}", "role": "friend", "citations": [{"citationId": "{{{backing}}}"}]}"""))
            .GetProperty("associationId").GetGuid();

        Guid memo = (await EditAsync(
            "create_memo",
            $$$"""
            {"title": "Her birth", "links": [
              {"relationshipId": "{{{step}}}"}, {"factId": "{{{anaBirth}}}"}, {"personId": "{{{ana}}}"},
              {"citationId": "{{{naming}}}"}, {"factId": "{{{carlosBirth}}}"}]}
            """)).GetProperty("memoId").GetGuid();

        JsonElement[] issues = await IssuesAsync(factory, web, ct);

        JsonElement Issue(string kind, Guid record) => Assert.Single(issues, i =>
            i.GetProperty("kind").GetString() == kind && i.GetProperty("record").GetProperty("id").GetGuid() == record);

        static string[] Titles(JsonElement issue) =>
        [
            .. issue.GetProperty("untrusted").GetProperty("records").EnumerateArray()
                .Select(r => $"{r.GetProperty("title").GetString()}|{r.GetProperty("locator").GetString()}"),
        ];

        Assert.Equal(
            [$"person {pedro}", $"fact {pedroBaptism}", $"fact {pedroBirth}"],
            Records(Issue("fact_before_birth", pedro)));
        Assert.Equal(
            [$"person {elder}", $"person {jose}", $"relationship {young}", $"fact {joseBirth}", $"fact {elderBirth}"],
            Records(Issue("parent_not_older", elder)));
        Assert.Equal(
            [$"person {late}", $"person {maria}", $"relationship {posthumous}", $"fact {lateBirth}", $"fact {mariaDeath}"],
            Records(Issue("born_after_parent_death", late)));
        Assert.Equal(
            [$"person {dario}", $"person {carmen}", .. ById("relationship", doubled)],
            Records(Issue("duplicate_relationship", dario)));
        Assert.Equal([$"citation {naming}", $"person {ana}"], Records(Issue("citation_about_living", naming)));
        Assert.Equal(
            [$"citation {backing}", $"person {ana}", $"association {friendship}", $"fact {anaBirth}", $"relationship {step}"],
            Records(Issue("citation_about_living", backing)));
        Assert.Equal(
            [$"memo {memo}", $"person {ana}", $"citation {naming}", $"fact {anaBirth}", $"relationship {step}"],
            Records(Issue("memo_about_living", memo)));
        Assert.Equal(
            [$"person {carlos}", $"person {ana}", $"fact {carlosDeath}"],
            Records(Issue("living_name_in_text", carlos)));

        Assert.Equal(
            ["Elder Child|", "Jose Young|", "|", "|", "|"],
            Titles(Issue("parent_not_older", elder)));
        Assert.Equal(
            ["Her birth|", "Ana Cruz|", "Alpha register|folio 1", "|", "|"],
            Titles(Issue("memo_about_living", memo)));
        Assert.Equal(
            ["Alpha register|folio 1", "Ana Cruz|"],
            Titles(Issue("citation_about_living", naming)));
    }

    [Fact]
    public async Task A_person_who_is_their_own_ancestor_is_one_issue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        Task<Guid> PersonAsync(string name) => McpTestClient.CreatePersonAsync(mcp, name, ct);

        async Task<Guid> RelateAsync(Guid parent, Guid child, string type = "birth", string? status = null) =>
            (await McpTestClient.CallOkAsync(
                mcp,
                "create_relationship",
                $$$"""{"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}", "relationshipType": "{{{type}}}"{{{(status is null ? "" : $", \"status\": \"{status}\"")}}}}""",
                ct)).GetProperty("relationshipId").GetGuid();

        // Two people who are each other's parent, and three in a ring.
        Guid ana = await PersonAsync("Ana Pair");
        Guid ben = await PersonAsync("Ben Pair");
        Guid[] pair = [await RelateAsync(ana, ben), await RelateAsync(ben, ana, "adopted")];
        Guid carlos = await PersonAsync("Carlos Ring");
        Guid dolores = await PersonAsync("Dolores Ring");
        Guid elena = await PersonAsync("Elena Ring");
        Guid[] ring = [await RelateAsync(carlos, dolores), await RelateAsync(dolores, elena, "unknown"), await RelateAsync(elena, carlos)];

        // A loop that needs a disproven relationship, and one that needs a step relationship.
        Guid felix = await PersonAsync("Felix Disproven");
        Guid gloria = await PersonAsync("Gloria Disproven");
        await RelateAsync(felix, gloria);
        await RelateAsync(gloria, felix, status: "disproven");
        Guid hector = await PersonAsync("Hector Step");
        Guid ines = await PersonAsync("Ines Step");
        await RelateAsync(hector, ines);
        await RelateAsync(ines, hector, "step");

        JsonElement[] issues = await IssuesAsync(factory, web, ct);

        Assert.All(issues, i => Assert.Equal("parent_child_loop", i.GetProperty("kind").GetString()));
        Assert.Equal(2, issues.Length);
        foreach ((Guid[] people, Guid[] relationships) in new[] { (new[] { ana, ben }, pair), (new[] { carlos, dolores, elena }, ring) })
        {
            Guid[] byId = [.. people.Order()];
            JsonElement issue = Assert.Single(issues, i => i.GetProperty("record").GetProperty("id").GetGuid() == byId[0]);
            Assert.Equal("data", issue.GetProperty("category").GetString());
            Assert.False(issue.GetProperty("canMakePrivate").GetBoolean());
            Assert.Equal(
                [.. ById("person", people), .. ById("relationship", relationships)],
                Records(issue));
            Assert.Equal(byId[1..].Order(), issue.GetProperty("personIds").EnumerateArray().Select(p => p.GetGuid()).Order());
        }
    }

    [Fact]
    public async Task A_citation_loaded_twice_is_listed_with_both_citations()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // The same record saved twice, its names linked to different people, both dead so that neither citation shows the living.
        async Task<Guid> LoadAsync(string title, string locator, string name)
        {
            Guid person = await McpTestClient.CreatePersonAsync(mcp, name, ct);
            await McpTestClient.AddFactAsync(mcp, "death", "subject", person, "1900", ct);
            HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
            {
                source = new { title },
                citation = new { locator, repositories = new[] { new { repositoryName = "Archive", url = "https://example.org/page" } } },
                names = new[] { new { @ref = "a", nameAsWritten = "José Cruz", personId = person } },
            }, ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        }

        Guid first = await LoadAsync("Baptisms", "f. 23v", "Jose Cruz");
        Guid second = await LoadAsync("Parish box", "F. 23V", "Another Cruz");

        JsonElement issue = Assert.Single(await IssuesAsync(factory, web, ct));

        Guid[] ids = [.. new[] { first, second }.Order()];
        Assert.Equal("duplicate_citation", issue.GetProperty("kind").GetString());
        Assert.Equal("data", issue.GetProperty("category").GetString());
        Assert.Equal("citation", issue.GetProperty("record").GetProperty("type").GetString());
        Assert.Equal(ids[0], issue.GetProperty("record").GetProperty("id").GetGuid());
        Assert.Equal(ById("citation", ids), Records(issue));
        Assert.Empty(issue.GetProperty("personIds").EnumerateArray());
        Assert.False(issue.GetProperty("canMakePrivate").GetBoolean());

        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, "/api/issues/make-private", new { keys = new[] { issue.GetProperty("key").GetString() } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Single(await IssuesAsync(factory, web, ct));

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/citations/{second}", null, ct)).StatusCode);
        Assert.Empty(await IssuesAsync(factory, web, ct));
    }

    [Fact]
    public async Task A_parent_or_child_added_again_is_saved_and_listed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);

        Task<Guid> PersonAsync(string name) => WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);

        // A parent added twice from the child's page, and a child added twice from the parent's.
        Guid rosa = await PersonAsync("Rosa Child");
        Guid pedro = await PersonAsync("Pedro Parent");
        Guid[] fromChild =
        [
            await RelativeAsync(web, rosa, "parent", pedro, "relationshipId", ct),
            await RelativeAsync(web, rosa, "parent", pedro, "relationshipId", ct),
        ];
        Guid ana = await PersonAsync("Ana Parent");
        Guid luis = await PersonAsync("Luis Child");
        Guid[] fromParent =
        [
            await RelativeAsync(web, ana, "child", luis, "relationshipId", ct),
            await RelativeAsync(web, ana, "child", luis, "relationshipId", ct),
        ];

        JsonElement[] issues = await IssuesAsync(factory, web, ct);

        Assert.Equal(2, issues.Length);
        Assert.All(issues, i => Assert.Equal("duplicate_relationship", i.GetProperty("kind").GetString()));
        foreach ((Guid child, Guid parent, Guid[] relationships) in new[] { (rosa, pedro, fromChild), (luis, ana, fromParent) })
        {
            JsonElement issue = Assert.Single(issues, i => i.GetProperty("record").GetProperty("id").GetGuid() == child);
            Assert.Equal([$"person {child}", $"person {parent}", .. ById("relationship", relationships)], Records(issue));
        }
    }

    [Fact]
    public async Task A_couple_recorded_twice_is_listed_unless_every_fact_is_dated()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);

        Task<Guid> PersonAsync(string name) => WebTestClient.CreateAsync(web, "/api/persons", new { nameAsWritten = name }, ct);

        Task<Guid> CoupleAsync(Guid one, Guid other, string type = "marriage") =>
            RelativeAsync(web, one, "spouse", other, "factId", ct, type);

        async Task DateAsync(Guid fact, string date) =>
            Assert.Equal(
                HttpStatusCode.NoContent,
                (await WebTestClient.SendJsonAsync(
                    web, HttpMethod.Put, $"/api/facts/{fact}", new { value = (string?)null, date, placeId = (Guid?)null }, ct)).StatusCode);

        // Two undated marriages, one dated beside one undated, and a marriage with a partnership.
        Guid ana = await PersonAsync("Ana Undated");
        Guid ben = await PersonAsync("Ben Undated");
        Guid[] undated = [await CoupleAsync(ana, ben), await CoupleAsync(ben, ana)];
        Guid carlos = await PersonAsync("Carlos Halfdated");
        Guid dolores = await PersonAsync("Dolores Halfdated");
        Guid[] halfDated = [await CoupleAsync(carlos, dolores, "partnership"), await CoupleAsync(carlos, dolores, "partnership")];
        await DateAsync(halfDated[0], "1900");
        Guid elena = await PersonAsync("Elena Both");
        Guid felix = await PersonAsync("Felix Both");
        await CoupleAsync(elena, felix);
        await CoupleAsync(elena, felix, "partnership");

        JsonElement[] issues = await IssuesAsync(factory, web, ct);

        static JsonElement About(JsonElement[] issues, params Guid[] people) =>
            Assert.Single(issues, i => i.GetProperty("record").GetProperty("id").GetGuid() == people.Order().First());

        Assert.Equal(2, issues.Length);
        Assert.All(issues, i => Assert.Equal("duplicate_couple_fact", i.GetProperty("kind").GetString()));
        foreach ((Guid[] people, Guid[] facts, string type) in new[]
        {
            (new[] { ana, ben }, undated, "marriage"), (new[] { carlos, dolores }, halfDated, "partnership"),
        })
        {
            JsonElement issue = About(issues, people);
            Assert.Equal("data", issue.GetProperty("category").GetString());
            Assert.Equal(type, issue.GetProperty("factType").GetString());
            Assert.False(issue.GetProperty("canMakePrivate").GetBoolean());
            Assert.Equal([.. ById("person", people), .. ById("fact", facts)], Records(issue));
            Assert.Equal([people.Order().Last()], issue.GetProperty("personIds").EnumerateArray().Select(p => p.GetGuid()));
        }

        // Once every fact of a couple is dated, they are no longer listed.
        await DateAsync(halfDated[1], "1905");
        JsonElement left = Assert.Single(await IssuesAsync(factory, web, ct));
        Assert.Equal(ById("person", ana, ben), Records(left).Take(2));
        await DateAsync(undated[0], "1890");
        await DateAsync(undated[1], "1891");
        Assert.Empty(await IssuesAsync(factory, web, ct));

        // A third marriage with no date joins the others in one issue.
        Guid third = await CoupleAsync(ana, ben);
        JsonElement joined = Assert.Single(await IssuesAsync(factory, web, ct));
        Assert.Equal([.. ById("person", ana, ben), .. ById("fact", [.. undated, third])], Records(joined));
    }

    [Fact]
    public async Task An_external_ID_several_people_carry_is_one_issue_from_every_write_that_takes_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        const string shared = "LZ6M-QX4";
        static string ExternalId(string value) => $$$"""{"system": "familysearch", "value": "{{{value}}}"}""";
        static object Body(string value) => new { system = "familysearch", value };

        async Task<Guid> CreateAsync(string name, string? value = null) =>
            (await McpTestClient.CallOkAsync(
                mcp,
                "create_person",
                $$$"""{"nameAsWritten": "{{{name}}}"{{{(value is null ? "" : $", \"externalId\": {ExternalId(value)}")}}}}""",
                ct)).GetProperty("personId").GetGuid();

        Task<Guid> ExternalIdOfAsync(Guid person) => McpTestClient.ExternalIdOfAsync(mcp, person, ct);

        Task<JsonElement> UpdateAsync(Guid person, string lists) =>
            McpTestClient.CallOkAsync(mcp, "update_person", $$$"""{"personId": "{{{person}}}", {{{lists}}}}""", ct);

        Guid ana = await CreateAsync("Ana Reyes", shared);

        // Nobody shares an ID yet.
        Assert.Empty(await IssuesAsync(factory, web, ct));

        Guid byCreate = await CreateAsync("Berto Cruz", shared);

        Guid byAdding = await CreateAsync("Carla Santos");
        await UpdateAsync(byAdding, $$$""" "addExternalIds": [{{{ExternalId(shared)}}}] """);

        Guid byChanging = await CreateAsync("Dina Lim", "AAAA-111");
        await UpdateAsync(
            byChanging,
            $$$""" "changeExternalIds": [{"id": "{{{await ExternalIdOfAsync(byChanging)}}}", "system": "familysearch", "value": "{{{shared}}}"}] """);

        Guid byPost = await CreateAsync("Elias Tan");
        Assert.Equal(
            HttpStatusCode.OK,
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{byPost}/external-ids", Body(shared), ct)).StatusCode);

        Guid byPut = await CreateAsync("Fe Ramos", "BBBB-222");
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/external-ids/{await ExternalIdOfAsync(byPut)}", Body(shared), ct))
                .StatusCode);

        Guid byCitation = await CreateAsync("Gil Ong");
        await McpTestClient.CallOkAsync(
            mcp,
            "add_citation",
            $$$"""
            {
              "source": {"title": "Register"},
              "citation": {},
              "names": [{"ref": "a", "nameAsWritten": "Gil", "personId": "{{{byCitation}}}", "externalId": {{{ExternalId(shared)}}}}]
            }
            """,
            ct);

        Guid[] people = [ana, byCreate, byAdding, byChanging, byPost, byPut, byCitation];
        List<Guid> externalIds = [];
        foreach (Guid person in people)
        {
            externalIds.Add(await ExternalIdOfAsync(person));
        }

        JsonElement issue = Assert.Single(await IssuesAsync(factory, web, ct), i => i.GetProperty("category").GetString() == "data");

        Assert.Equal("shared_external_id", issue.GetProperty("kind").GetString());
        Assert.Equal("familysearch", issue.GetProperty("detail").GetString());
        Assert.Equal(people.Order().First(), issue.GetProperty("record").GetProperty("id").GetGuid());
        Assert.False(issue.GetProperty("canMakePrivate").GetBoolean());
        Assert.Equal([.. ById("person", people), .. ById("external_id", [.. externalIds])], Records(issue));
        Assert.All(
            issue.GetProperty("untrusted").GetProperty("records").EnumerateArray().Skip(people.Length),
            r => Assert.Equal(shared, r.GetProperty("title").GetString()));

        // A person cannot be given the ID they carry a second time.
        await McpTestClient.AssertRefusedAsync(
            mcp, "update_person", $$$"""{"personId": "{{{ana}}}", "addExternalIds": [{{{ExternalId(shared)}}}]}""", "external_id_exists", ct);
    }

    [Fact]
    public async Task The_list_reports_living_people_s_names_in_text_others_can_read()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        async Task SetVisitorsMaskedAsync(bool sourceFiles) =>
            Assert.Equal(
                HttpStatusCode.NoContent,
                (await PutLivingAsync(adminWeb, Audience("masked", sourceFiles: sourceFiles), Audience("visible"), ct)).StatusCode);
        await SetVisitorsMaskedAsync(true);

        Task<JsonElement> EditAsync(string tool, string arguments) => McpTestClient.CallOkAsync(mcp, tool, arguments, ct);

        async Task PutAsync(string url, object body) =>
            Assert.True((await WebTestClient.SendJsonAsync(web, HttpMethod.Put, url, body, ct)).IsSuccessStatusCode);

        // Ana and Ben are living; Carlos and Dolores are dead.
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        await McpTestClient.CreatePersonAsync(mcp, "Ben Santos", ct);
        Guid carlos = await McpTestClient.CreatePersonAsync(mcp, "Carlos Lim", ct);
        Guid dolores = await McpTestClient.CreatePersonAsync(mcp, "Dolores Lim", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", dolores, "1950", ct);
        const string Told = "Told by Ana Cruz.";

        // A birth with only parents on it. A tool writes one with a single parent; two of them take a direct write.
        async Task WriteBirthOfNoChildAsync(Guid[] parents)
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                new Actor(editor.Id, editor.UserName!, "test"),
                async (writes, token) =>
                {
                    Guid birth = await writes.CreateFactAsync("birth", null, "1930", null, 0, Told, token);
                    foreach (Guid parent in parents)
                    {
                        await writes.CreateFactParticipantAsync(birth, parent, "parent", null, token);
                    }
                },
                ct);
        }

        async Task<JsonElement> LoadAsync(string source, string citation = "\"locator\": \"folio 1\"", string names = "") =>
            await EditAsync("add_citation", $$$"""{"source": {{{{source}}}}, "citation": {{{{citation}}}}, "names": [{{{names}}}]}""");

        // Titles, file names, image names and the notes others read.
        Guid titled = (await LoadAsync("\"title\": \"Letters of ANA CRUZ\"")).GetProperty("sourceId").GetGuid();
        JsonElement parish = await LoadAsync(
            $"\"title\": \"Parish box\", \"notes\": \"{Told}\", \"holdings\": [{{\"repositoryName\": \"Town Hall\", \"note\": \"{Told}\"}}]",
            $"\"locator\": \"folio 2\", \"notes\": \"{Told}\"",
            $"{{\"ref\": \"a\", \"nameAsWritten\": \"A stranger\", \"notes\": \"{Told}\"}}");
        Guid parishSource = parish.GetProperty("sourceId").GetGuid();
        Guid parishCitation = parish.GetProperty("citationId").GetGuid();
        Guid file = await TestMedia.UploadToSourceAsync(
            web, parishSource, null, TestImages.Jpeg(600, 500), "ana_cruz.jpg", ct, name: "Ana Cruz at home");
        await PutAsync($"/api/media/{file}", new { name = "Ana Cruz at home", notes = Told });
        Guid image = await TestMedia.UploadToCitationAsync(web, parishCitation, TestImages.Png(), ct);
        await PutAsync($"/api/media/{image}", new { name = "Ana Cruz's baptism" });
        Guid repository = (await WebTestClient.GetOkAsync(web, "/api/repositories/list", ct))
            .GetProperty("results")[0].GetProperty("id").GetGuid();
        await PutAsync($"/api/repositories/{repository}", new { name = "Town Hall", notes = Told });
        Guid place = await McpTestClient.CreatePlaceAsync(mcp, "Maribojoc", null, ct);
        await EditAsync("update_place", $$$"""{"placeId": "{{{place}}}", "notes": "{{{Told}}}"}""");

        // Notes about the dead.
        await EditAsync("update_person", $$$"""{"personId": "{{{carlos}}}", "notes": "{{{Told}}}"}""");
        await EditAsync(
            "create_fact",
            $$$"""{"type": "death", "date": "1950", "notes": "{{{Told}}}", "participants": [{"personId": "{{{carlos}}}", "role": "subject"}]}""");
        await EditAsync("create_relationship", $$$"""{"parentPersonId": "{{{carlos}}}", "childPersonId": "{{{dolores}}}", "notes": "{{{Told}}}"}""");
        await EditAsync("create_association", $$$"""{"fromPersonId": "{{{carlos}}}", "toPersonId": "{{{dolores}}}", "role": "friend", "notes": "{{{Told}}}"}""");
        await WriteBirthOfNoChildAsync([carlos, ana]);
        Guid musing = (await EditAsync("create_memo", $$$"""{"title": "Where was Ana Cruz?", "text": "{{{Told}}}"}"""))
            .GetProperty("memoId").GetGuid();

        // A fact with only living parents on it is not reported, though reading a place or a citation can return its notes.
        await WriteBirthOfNoChildAsync([ana]);

        // What the app masks already, what is reported for linking to her, and private records.
        await EditAsync("update_person", $$$"""{"personId": "{{{ana}}}", "notes": "{{{Told}}}"}""");
        await EditAsync(
            "create_fact",
            $$$"""{"type": "residence", "notes": "{{{Told}}}", "participants": [{"personId": "{{{ana}}}", "role": "subject"}]}""");
        await EditAsync("create_relationship", $$$"""{"parentPersonId": "{{{ana}}}", "childPersonId": "{{{dolores}}}", "notes": "{{{Told}}}"}""");
        await EditAsync("create_association", $$$"""{"fromPersonId": "{{{carlos}}}", "toPersonId": "{{{ana}}}", "role": "friend", "notes": "{{{Told}}}"}""");
        await EditAsync("create_memo", $$$"""{"title": "Ana Cruz's family", "text": "{{{Told}}}", "links": [{"personId": "{{{ana}}}"}]}""");
        await LoadAsync(
            "\"title\": \"Vital records\"",
            "\"notes\": \"Ana Cruz and Ben Santos attended.\"",
            $"{{\"ref\": \"a\", \"personId\": \"{ana}\", \"notes\": \"{Told}\"}}");
        await LoadAsync($"\"title\": \"Diary of Ana Cruz\", \"notes\": \"{Told}\", \"isPrivate\": true", $"\"notes\": \"{Told}\"");
        await LoadAsync("\"title\": \"Family papers\"", $"\"notes\": \"{Told}\", \"isPrivate\": true");
        await EditAsync("create_memo", """{"title": "Ana Cruz again", "isPrivate": true}""");

        static string[] Sorted(IEnumerable<string> rows) => [.. rows.Order(StringComparer.Ordinal)];

        static string Named(string detail, string type, string record, string people = "Ana Cruz") =>
            $"living_name_in_text | {detail} | {type} | {record} | {people}";

        string[] fileRows = [Named("file_name", "source", "Parish box"), Named("notes", "source", "Parish box")];
        string[] otherRows =
        [
            "citation_about_living | names | citation | Vital records | Ana Cruz",
            "memo_about_living |  | memo | Ana Cruz's family | Ana Cruz",
            Named("title", "source", "Letters of ANA CRUZ"),
            Named("notes", "source", "Parish box"),
            Named("notes", "source", "Parish box"),
            Named("notes", "citation", "Parish box"),
            Named("notes", "citation", "Parish box"),
            Named("file_name", "citation", "Parish box"),
            Named("notes", "repository", "Town Hall"),
            Named("notes", "place", "Maribojoc"),
            Named("notes", "person", "Carlos Lim"),
            Named("notes", "person", "Carlos Lim"),
            Named("notes", "person", "Carlos Lim"),
            Named("notes", "person", "Carlos Lim"),
            Named("notes", "person", "Dolores Lim"),
            Named("title", "memo", "Where was Ana Cruz?"),
            Named("text", "memo", "Where was Ana Cruz?"),
            Named("notes", "citation", "Vital records", "Ben Santos"),
        ];
        JsonElement[] issues = await IssuesAsync(factory, web, ct);
        Assert.Equal(Sorted([.. otherRows, .. fileRows]), Sorted(issues.Select(Row)));
        Assert.Equal(issues.Length, issues.Select(i => i.GetProperty("key").GetString()).Distinct().Count());

        // Text on a row beside the record it is reported on names that row too.
        Assert.Equal(
            ["association", "citation_image", "citation_name", "fact", "holding", "media", "relationship"],
            Sorted(issues
                .Where(i => i.GetProperty("kind").GetString() == "living_name_in_text")
                .SelectMany(i => i.GetProperty("records").EnumerateArray().Skip(1))
                .Select(r => r.GetProperty("type").GetString()!)
                .Where(type => type != "person")
                .Distinct()));

        JsonElement title = issues.Single(i => i.GetProperty("record").GetProperty("id").GetGuid() == titled);
        Assert.Equal([ana], title.GetProperty("personIds").EnumerateArray().Select(p => p.GetGuid()));
        Assert.True(title.GetProperty("canMakePrivate").GetBoolean());
        Assert.All(
            issues,
            i => Assert.Equal(
                i.GetProperty("record").GetProperty("type").GetString() is "source" or "citation" or "memo",
                i.GetProperty("canMakePrivate").GetBoolean()));
        Assert.Contains(issues, i => i.GetProperty("record").GetProperty("id").GetGuid() == musing);

        // Source files switched off take their names and notes with them; a citation's images do not depend on the switch.
        await SetVisitorsMaskedAsync(false);
        Assert.Equal(Sorted(otherRows), Sorted((await IssuesAsync(factory, web, ct)).Select(Row)));

        // Memos switched off take their titles and texts with them.
        await SetVisitorsAsync(adminWeb, Audience("masked", memos: false), ct);
        Assert.Equal(
            Sorted([.. otherRows.Where(r => !r.Contains(" | memo | ", StringComparison.Ordinal)), .. fileRows]),
            Sorted((await IssuesAsync(factory, web, ct)).Select(Row)));
    }

    [Fact]
    public async Task An_issue_names_the_same_date_on_every_read_when_two_deaths_end_on_the_same_day()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Without sorts Postgres hashes rows to tell them apart, as it does in a large tree, so they come back in no useful order.
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new($"{connectionString};Options=-c enable_sort=off");
        (string token, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, token);

        // Both deaths end with 1890, so the one with the lower ID is named, whatever order the rows come back in.
        Dictionary<Guid, string> expected = [];
        for (int i = 0; i < 8; i++)
        {
            Guid person = await McpTestClient.CreatePersonAsync(mcp, $"Person {i}", ct);
            string[] deaths = i % 2 == 0 ? ["1890", "bet 1888 and 1890"] : ["bet 1888 and 1890", "1890"];
            Guid first = await McpTestClient.AddFactAsync(mcp, "death", "subject", person, deaths[0], ct);
            Guid second = await McpTestClient.AddFactAsync(mcp, "death", "subject", person, deaths[1], ct);
            await McpTestClient.AddFactAsync(mcp, "residence", "subject", person, "1895", ct);
            expected[person] = first.CompareTo(second) < 0 ? deaths[0] : deaths[1];
        }

        JsonElement[] issues = await IssuesAsync(factory, web, ct);
        Assert.Equal(
            expected,
            issues.ToDictionary(i => i.GetProperty("record").GetProperty("id").GetGuid(), i => i.GetProperty("otherDate").GetString()!));
    }

    [Fact]
    public async Task The_list_answers_within_five_seconds_on_a_large_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;

        // A request on a small tree of its own first, so the timed one does not pay for starting the code up.
        await TimeListAsync(people: 40);
        (TimeSpan elapsed, int total) = await TimeListAsync(people: 20_000);

        Assert.True(total > 0);
        Assert.True(elapsed < TimeSpan.FromSeconds(5), $"The check and the list took {elapsed.TotalSeconds:F1} s.");

        async Task<(TimeSpan Elapsed, int Total)> TimeListAsync(int people)
        {
            string connectionString = await postgres.CreateEmptyDatabaseAsync();
            await using KapwaApiFactory factory = new(connectionString);
            (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
            using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
            await LivingSettings.SetVisitorsAsync(web, Audience("masked"), ct);
            await FillAsync(new TestDb(connectionString), people, ct);

            // The first check stores every issue, once. The timed one reads and compares the whole tree, as each later check does.
            await factory.CheckIssuesAsync(ct);

            Stopwatch watch = Stopwatch.StartNew();
            Assert.False(await factory.CheckIssuesAsync(ct));
            JsonElement list = await WebTestClient.GetOkAsync(web, "/api/issues", ct);
            return (watch.Elapsed, list.GetProperty("total").GetInt32());
        }
    }

    // Fills a tree with so many people, half of them living: two facts each, a child for all but the last born, and a citation of
    // its own source for every second person, which names two people, backs a fact and writes a living person's full name in its notes.
    private static async Task FillAsync(TestDb db, int people, CancellationToken ct)
    {
        int living = people / 2;
        int citations = people / 2;

        // The ID of the nth row of a table, from a digit that tells the tables apart.
        static string Id(int table, string n) => $"('0000000{table}-0000-0000-0000-' || lpad(({n})::text, 12, '0'))::uuid";
        static string Name(string n) => $"'Ana' || ({n}) || ' Reyes' || (({n}) % 500)";
        static string Rows(int count) => $"FROM generate_series(1, {count}) AS n";

        // The first half are born lately and have a residence; the rest were born long ago and have died.
        string born = $"(CASE WHEN n <= {living} THEN 1950 + n % 60 ELSE 1800 + n % 100 END)";

        string[] statements =
        [
            $"""INSERT INTO "Persons" ("Id", "Version", "CreatedAt", "Sex") SELECT {Id(1, "n")}, 1, now(), 'unknown' {Rows(people)}""",
            $"""
            INSERT INTO "PersonNames" ("Id", "Version", "CreatedAt", "PersonId", "NameAsWritten", "Order", "SortKey", "SearchText")
            SELECT {Id(2, "n")}, 1, now(), {Id(1, "n")}, {Name("n")}, 0, lower({Name("n")}), lower({Name("n")}) {Rows(people)}
            """,
            $"""
            INSERT INTO "NameParts" ("Id", "Version", "CreatedAt", "PersonNameId", "Position", "Type", "Value", "SearchText")
            SELECT {Id(3, "n * 2 + part")}, 1, now(), {Id(2, "n")}, part,
                CASE part WHEN 0 THEN 'given' ELSE 'surname' END,
                CASE part WHEN 0 THEN 'Ana' || n ELSE 'Reyes' || (n % 500) END,
                CASE part WHEN 0 THEN 'ana' || n ELSE 'reyes' || (n % 500) END
            {Rows(people)}, generate_series(0, 1) AS part
            """,
            $"""
            INSERT INTO "Facts" ("Id", "Version", "CreatedAt", "Type", "Date", "SortDate", "DateQualifier", "Calendar", "Order")
            SELECT {Id(4, "n")}, 1, now(), 'birth', {born}::text, make_date({born}, 1, 1), 'exact', 'gregorian', 0 {Rows(people)}
            UNION ALL
            SELECT {Id(4, $"{people} + n")}, 1, now(), CASE WHEN n <= {living} THEN 'residence' ELSE 'death' END,
                ({born} + 40)::text, make_date({born} + 40, 1, 1), 'exact', 'gregorian', 0 {Rows(people)}
            """,
            $"""
            INSERT INTO "FactParticipants" ("Id", "Version", "CreatedAt", "FactId", "PersonId", "Role")
            SELECT {Id(5, "n")}, 1, now(), {Id(4, "n")}, {Id(1, "n")}, 'child' {Rows(people)}
            UNION ALL
            SELECT {Id(5, $"{people} + n")}, 1, now(), {Id(4, $"{people} + n")}, {Id(1, "n")}, 'subject' {Rows(people)}
            """,
            $"""
            INSERT INTO "Relationships" ("Id", "Version", "CreatedAt", "FromPersonId", "ToPersonId", "RelationshipType", "Order")
            SELECT {Id(6, "n")}, 1, now(), {Id(1, "n")}, {Id(1, "n + 31")}, 'birth', 0 {Rows(people - 31)}
            """,
            $"""
            INSERT INTO "Sources" ("Id", "Version", "CreatedAt", "Title", "Calendar", "SearchText")
            SELECT {Id(7, "n")}, 1, now(), 'Register ' || n, 'gregorian', 'register ' || n {Rows(citations)}
            """,
            $"""
            INSERT INTO "Citations" ("Id", "Version", "CreatedAt", "SourceId", "Locator", "Notes", "Calendar", "TranscriptionRevision", "TranscriptionSearchText")
            SELECT {Id(8, "n")}, 1, now(), {Id(7, "n")}, 'no. ' || n, 'Told by ' || {Name($"1 + n % {living}")} || ' at the house.',
                'gregorian', 0, ''
            {Rows(citations)}
            """,
            $"""
            INSERT INTO "CitationNames" ("Id", "Version", "CreatedAt", "CitationId", "Position", "NameAsWritten", "PersonId", "SearchText")
            SELECT {Id(9, "n * 2 + at")}, 1, now(), {Id(8, "n")}, at, 'A name', {Id(1, $"1 + (n * 2 + at) % {people}")}, 'a name'
            {Rows(citations)}, generate_series(0, 1) AS at
            """,
            $"""
            INSERT INTO "CitationLinks" ("Id", "Version", "CreatedAt", "CitationId", "Position", "FactId", "CreatedTarget")
            SELECT {Id(1, "n")}, 1, now(), {Id(8, "n")}, 0, {Id(4, $"1 + (n * 3) % {people * 2}")}, false {Rows(citations)}
            """,
            "ANALYZE",
        ];
        foreach (string statement in statements)
        {
            await db.ExecuteAsync(statement, ct);
        }
    }

    [Fact]
    public async Task A_dismissed_issue_stays_dismissed_until_its_values_change()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // A baptism before the birth, a citation that names a living person, and her name in one source's title and notes.
        // A new instance masks visitors.
        Guid pedro = await McpTestClient.CreatePersonAsync(mcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(mcp, "birth", "child", pedro, "1892", ct);
        Guid baptism = await McpTestClient.AddFactAsync(mcp, "baptism", "child", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        Guid ben = await McpTestClient.CreatePersonAsync(mcp, "Ben Santos", ct);
        Guid citation = (await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct))
            .GetProperty("citationId").GetGuid();
        await McpTestClient.CallOkAsync(
            mcp, "add_citation", """{"source": {"title": "Letters of Ana Cruz", "notes": "From Ana Cruz."}, "citation": {}, "names": []}""", ct);

        const string Data = "fact_before_birth |  | person | Pedro Reyes | ";
        const string Cited = "citation_about_living | names | citation | Register | Ana Cruz";
        const string Title = "living_name_in_text | title | source | Letters of Ana Cruz | Ana Cruz";
        const string Notes = "living_name_in_text | notes | source | Letters of Ana Cruz | Ana Cruz";
        Assert.Equal([Data, Cited, Notes, Title], Sorted(await IssuesAsync(factory, web, ct)));

        async Task<string[]> RowsAsync(string state)
        {
            await factory.CheckIssuesAsync(ct);
            return Sorted((await WebTestClient.GetOkAsync(web, $"/api/issues?state={state}", ct)).GetProperty("results").EnumerateArray());
        }

        async Task<ReadIssue> ReadAsync(string row)
        {
            JsonElement issue = (await IssuesAsync(factory, web, ct)).Single(i => Row(i) == row);
            return new ReadIssue(issue.GetProperty("key").GetString(), issue.GetProperty("fingerprint").GetString());
        }

        Task<HttpResponseMessage> DismissAsync(params ReadIssue[] issues) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/dismiss", new { issues }, ct);

        async Task DismissedAsync(params ReadIssue[] issues) => Assert.Equal(issues.Length, await CountAsync(await DismissAsync(issues), ct));

        async Task<int> RestoreAsync(params string[] keys) =>
            await CountAsync(await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/restore", new { keys }, ct), ct);

        async Task DateBaptismAsync(string date) =>
            Assert.Equal(
                HttpStatusCode.NoContent,
                (await WebTestClient.SendJsonAsync(
                    web, HttpMethod.Put, $"/api/facts/{baptism}", new { value = (string?)null, date, placeId = (Guid?)null }, ct)).StatusCode);

        // Dismissed, it moves to the other list; another impossible date is a new value, so it is open again.
        await DismissedAsync(await ReadAsync(Data));
        Assert.Equal([Cited, Notes, Title], await RowsAsync("open"));
        Assert.Equal([Data], await RowsAsync("dismissed"));
        await DateBaptismAsync("1889");
        Assert.Equal([Data, Cited, Notes, Title], await RowsAsync("open"));
        Assert.Empty(await RowsAsync("dismissed"));

        // Dismissed again, on the one row its key has, and restored.
        ReadIssue data = await ReadAsync(Data);
        await DismissedAsync(data);
        await DismissedAsync(data);
        Assert.Equal([Data], await RowsAsync("dismissed"));
        Assert.Equal(1, await RestoreAsync(data.Key!));
        Assert.Equal([Data, Cited, Notes, Title], await RowsAsync("open"));

        // A second living person named on the citation is a change to what the issue says.
        await DismissedAsync(await ReadAsync(Cited));
        Assert.DoesNotContain(Cited, await RowsAsync("open"));
        Assert.True((await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/citations/{citation}/names", new { nameAsWritten = "Ben", personId = ben }, ct)).IsSuccessStatusCode);
        Assert.Contains("citation_about_living | names | citation | Register | Ana Cruz, Ben Santos", await RowsAsync("open"));
        Assert.Empty(await RowsAsync("dismissed"));

        // What changed after it was read is not dismissed unseen, nor is anything sent with it.
        ReadIssue stale = await ReadAsync(Data);
        await DateBaptismAsync("1888");
        HttpResponseMessage changed = await DismissAsync(await ReadAsync(Title), stale);
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
        Assert.Equal("issue_changed", (await changed.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Empty(await RowsAsync("dismissed"));

        // Two texts of one record are two issues.
        ReadIssue title = await ReadAsync(Title);
        await DismissedAsync(title);
        Assert.Contains(Notes, await RowsAsync("open"));
        Assert.Equal([Title], await RowsAsync("dismissed"));

        // A key that names no issue is passed over and not counted; an issue that is open already is left so.
        ReadIssue gone = new("fact_before_birth:gone", "gone");
        Assert.Equal(0, await CountAsync(await DismissAsync(gone), ct));
        Assert.Equal(1, await CountAsync(await DismissAsync(gone, title), ct));
        Assert.Equal(1, await RestoreAsync(gone.Key!, data.Key!));
        Assert.Equal([Title], await RowsAsync("dismissed"));

        async Task AssertInvalidAsync(string action, object body)
        {
            HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/issues/{action}", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        string[] tooMany = [.. Enumerable.Range(0, 101).Select(i => $"key {i}")];
        foreach (string action in new[] { "restore", "make-private" })
        {
            foreach (object body in new object[] { new { }, new { keys = Array.Empty<string>() }, new { keys = tooMany }, new { keys = new string?[] { null } } })
            {
                await AssertInvalidAsync(action, body);
            }
        }

        foreach (ReadIssue?[]? issues in new ReadIssue?[]?[]
        {
            null, [], [.. tooMany.Select(k => new ReadIssue(k, "values"))], [null], [new ReadIssue(null, "values")], [new ReadIssue(data.Key)],
        })
        {
            await AssertInvalidAsync("dismiss", new { issues });
        }

        static string[] Sorted(IEnumerable<JsonElement> issues) =>
        [
            .. issues.Select(Row).OrderBy(r => IssueKindOrder(r)).ThenBy(r => r, StringComparer.Ordinal),
        ];

        static int IssueKindOrder(string row) =>
            row.StartsWith("fact", StringComparison.Ordinal) ? 0 : row.StartsWith("citation", StringComparison.Ordinal) ? 1 : 2;
    }

    [Fact]
    public async Task A_dismissal_ends_for_good_once_a_check_finds_its_issue_gone_or_changed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // Two baptisms before their births; only the first one's date changes.
        async Task<Guid> BaptisedEarlyAsync(string name)
        {
            Guid person = await McpTestClient.CreatePersonAsync(mcp, name, ct);
            await McpTestClient.AddFactAsync(mcp, "birth", "child", person, "1892", ct);
            return await McpTestClient.AddFactAsync(mcp, "baptism", "child", person, "1890", ct);
        }

        Guid baptism = await BaptisedEarlyAsync("Pedro Reyes");
        await BaptisedEarlyAsync("Ana Cruz");
        const string Pedro = "fact_before_birth |  | person | Pedro Reyes | ";
        const string Ana = "fact_before_birth |  | person | Ana Cruz | ";

        async Task<string[]> RowsAsync(string state) =>
            [.. (await WebTestClient.GetOkAsync(web, $"/api/issues?state={state}", ct)).GetProperty("results").EnumerateArray().Select(Row)];

        // The date is changed and the tree checked, as happens when the writes are some time apart.
        async Task DateAndCheckAsync(string date)
        {
            HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
                web, HttpMethod.Put, $"/api/facts/{baptism}", new { value = (string?)null, date, placeId = (Guid?)null }, ct);
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
            await factory.CheckIssuesAsync(ct);
        }

        await DismissAllAsync(factory, web, 2, ct);

        // Corrected, the issue is gone. The same wrong date written again is news, so it is open.
        await DateAndCheckAsync("1893");
        Assert.Equal([Ana], await RowsAsync("dismissed"));
        await DateAndCheckAsync("1890");
        Assert.Equal([Pedro], await RowsAsync("open"));
        Assert.Equal([Ana], await RowsAsync("dismissed"));

        // The same goes for another wrong date and then the one that was dismissed.
        await DismissAllAsync(factory, web, 1, ct);
        await DateAndCheckAsync("1889");
        await DateAndCheckAsync("1890");
        Assert.Equal([Pedro], await RowsAsync("open"));
        Assert.Equal([Ana], await RowsAsync("dismissed"));

        // Each end is audited as the check's own write, by no user.
        List<AuditEntry> ends =
            [.. (await TestAudit.EntriesAsync(factory, ct)).Where(e => e is { RecordType: "dismissed_issue", OperationType: AuditOperationType.Delete })];
        Assert.Equal(2, ends.Count);
        Assert.All(ends, e => Assert.Equal((Guid.Empty, "issue_check"), (e.ActorUserId, e.ClientId)));
    }

    [Fact]
    public async Task A_dismissal_outlasts_access_settings_that_only_hide_its_issue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string adminToken, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, adminToken);
        await SetVisitorsAsync(web, Audience("masked"), ct);

        // Living people's names on a repository, and on a source's title and its file, which only the source files switch opens.
        await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        await McpTestClient.CreatePersonAsync(mcp, "Ben Santos", ct);
        Guid source = (await McpTestClient.CallOkAsync(
            mcp, "add_citation", """{"source": {"title": "Letters of Ana Cruz"}, "citation": {}, "names": []}""", ct))
            .GetProperty("sourceId").GetGuid();
        await TestMedia.UploadToSourceAsync(web, source, null, [1, 2, 3], "scan.bin", ct, "Letter to Ana Cruz");
        Guid repository = (await (await WebTestClient.SendJsonAsync(
                web, HttpMethod.Post, "/api/repositories", new { name = "Family box", notes = "Kept by Ben Santos.", url = (string?)null }, ct))
            .Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        const string Title = "living_name_in_text | title | source | Letters of Ana Cruz | Ana Cruz";
        const string FileName = "living_name_in_text | file_name | source | Letters of Ana Cruz | Ana Cruz";
        const string Box = "living_name_in_text | notes | repository | Family box | Ben Santos";
        await DismissAllAsync(factory, web, 3, ct);

        async Task<string[]> RowsAsync(string state)
        {
            await factory.CheckIssuesAsync(ct);
            return
            [
                .. (await WebTestClient.GetOkAsync(web, $"/api/issues?state={state}", ct)).GetProperty("results").EnumerateArray()
                    .Select(Row).Order(StringComparer.Ordinal),
            ];
        }

        await SetVisitorsAsync(web, Audience("masked", sourceFiles: false), ct);
        Assert.Equal([Box, Title], await RowsAsync("dismissed"));
        await SetVisitorsAsync(web, Audience("visible"), ct);
        Assert.Empty(await RowsAsync("dismissed"));
        await SetVisitorsAsync(web, Audience("masked"), ct);
        Assert.Equal([FileName, Box, Title], await RowsAsync("dismissed"));
        Assert.Empty(await RowsAsync("open"));

        // A correction made while the settings hide the issue still ends its dismissal.
        async Task NoteAsync(string? notes) => Assert.True((await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/repositories/{repository}", new { name = "Family box", notes, url = (string?)null }, ct)).IsSuccessStatusCode);

        await SetVisitorsAsync(web, Audience("visible"), ct);
        await NoteAsync(null);
        Assert.Empty(await RowsAsync("open"));
        await NoteAsync("Kept by Ben Santos.");
        await SetVisitorsAsync(web, Audience("masked"), ct);
        Assert.Equal([Box], await RowsAsync("open"));
        Assert.Equal([FileName, Title], await RowsAsync("dismissed"));
    }

    [Fact]
    public async Task Make_private_takes_several_records_at_once_and_refuses_a_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // Visitors do not read memos by default, and a memo no masked audience reads has no issue.
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);

        Guid pedro = await McpTestClient.CreatePersonAsync(mcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(mcp, "birth", "child", pedro, "1892", ct);
        await McpTestClient.AddFactAsync(mcp, "baptism", "child", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        Guid source = (await McpTestClient.CallOkAsync(
            mcp, "add_citation", """{"source": {"title": "Letters of Ana Cruz"}, "citation": {}, "names": []}""", ct))
            .GetProperty("sourceId").GetGuid();
        Guid citation = (await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct))
            .GetProperty("citationId").GetGuid();
        Guid memo = (await McpTestClient.CallOkAsync(
            mcp, "create_memo", $$$"""{"title": "Her family", "links": [{"personId": "{{{ana}}}"}]}""", ct))
            .GetProperty("memoId").GetGuid();

        JsonElement[] issues = await IssuesAsync(factory, web, ct);
        string KeyOf(string type) => issues.Single(i => i.GetProperty("record").GetProperty("type").GetString() == type).GetProperty("key").GetString()!;
        string[] records = [KeyOf("source"), KeyOf("citation"), KeyOf("memo")];

        async Task<bool[]> PrivateAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            return
            [
                (await db.Sources.AsNoTracking().SingleAsync(s => s.Id == source, ct)).IsPrivate,
                (await db.Citations.AsNoTracking().SingleAsync(c => c.Id == citation, ct)).IsPrivate,
                (await db.Memos.AsNoTracking().SingleAsync(m => m.Id == memo, ct)).IsPrivate,
            ];
        }

        Task<HttpResponseMessage> MakePrivateAsync(string[] keys) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/make-private", new { keys }, ct);

        int audited = (await TestAudit.EntriesAsync(factory, ct)).Count;
        HttpResponseMessage refused = await MakePrivateAsync([.. records, KeyOf("person")]);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(new[] { false, false, false }, await PrivateAsync());
        Assert.Equal(audited, (await TestAudit.EntriesAsync(factory, ct)).Count);

        HashSet<Guid> before = [.. (await TestAudit.EntriesAsync(factory, ct)).Select(a => a.Id)];
        Assert.Equal(3, await CountAsync(await MakePrivateAsync(records), ct));
        Assert.Equal(new[] { true, true, true }, await PrivateAsync());
        List<AuditEntry> written = [.. (await TestAudit.EntriesAsync(factory, ct)).Where(a => !before.Contains(a.Id))];
        Assert.Equal(["citation", "memo", "source"], written.Select(a => a.RecordType).Order(StringComparer.Ordinal));
        Assert.Single(written.Select(a => a.BatchId).Distinct());
        Assert.Equal(["fact_before_birth"], (await IssuesAsync(factory, web, ct)).Select(i => i.GetProperty("kind").GetString()));

        // Sent again, none of them is an issue any more.
        Assert.Equal(0, await CountAsync(await MakePrivateAsync(records), ct));
    }

    [Fact]
    public async Task Only_editors_and_admins_read_or_change_issues()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (string viewerToken, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient visitor = WebTestClient.Anonymous(factory);
        await using McpClient viewerMcp = await McpTestClient.ConnectAsync(factory, viewerToken);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        async Task AssertAnswersAsync(HttpClient web, HttpStatusCode read, HttpStatusCode write)
        {
            Assert.Equal(read, (await web.GetAsync("/api/issues", ct)).StatusCode);
            foreach (string action in new[] { "dismiss", "restore", "make-private" })
            {
                // A visitor has no antiforgery token to send back.
                object body = action == "dismiss"
                    ? new { issues = new[] { new ReadIssue("fact_before_birth:gone", "gone") } }
                    : new { keys = new[] { "fact_before_birth:gone" } };
                HttpResponseMessage answer = web == visitor
                    ? await web.PostAsJsonAsync($"/api/issues/{action}", body, ct)
                    : await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/issues/{action}", body, ct);
                Assert.Equal(write, answer.StatusCode);
            }
        }

        await AssertAnswersAsync(editorWeb, HttpStatusCode.OK, HttpStatusCode.OK);
        await AssertAnswersAsync(adminWeb, HttpStatusCode.OK, HttpStatusCode.OK);
        await AssertAnswersAsync(viewerWeb, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden);
        await AssertAnswersAsync(visitor, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized);
        Assert.DoesNotContain("find_issues", (await viewerMcp.ListToolsAsync(cancellationToken: ct)).Select(t => t.Name));
    }

    [Fact]
    public async Task Reading_and_acting_on_issues_checks_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        async Task<JsonElement[]> ReadAsync() =>
            [.. (await WebTestClient.GetOkAsync(web, "/api/issues", ct)).GetProperty("results").EnumerateArray()];

        async Task<HttpResponseMessage> ActAsync(string action, object body) =>
            await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/issues/{action}", body, ct);

        static Guid RecordOf(JsonElement issue) => issue.GetProperty("record").GetProperty("id").GetGuid();

        // A baptism before the birth, and three citations naming a living person. A new instance masks visitors.
        Guid pedro = await McpTestClient.CreatePersonAsync(mcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(mcp, "birth", "child", pedro, "1892", ct);
        Guid baptism = await McpTestClient.AddFactAsync(mcp, "baptism", "child", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);

        async Task<Guid> LoadAsync(string title) =>
            (await McpTestClient.CallOkAsync(
                mcp, "add_citation", $$$"""{"source": {"title": "{{{title}}}"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct))
                .GetProperty("citationId").GetGuid();

        Guid hidden = await LoadAsync("Alpha register");
        Guid deleted = await LoadAsync("Beta register");
        Guid kept = await LoadAsync("Gamma register");

        Assert.Empty(await ReadAsync());
        await factory.CheckIssuesAsync(ct);
        Assert.Equal([hidden, deleted, kept, pedro], (await ReadAsync()).Select(RecordOf));

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(
                web, HttpMethod.Put, $"/api/facts/{baptism}", new { value = (string?)null, date = "1893", placeId = (Guid?)null }, ct)).StatusCode);
        JsonElement data = (await ReadAsync())[^1];
        Assert.Equal(pedro, RecordOf(data));
        string dataKey = data.GetProperty("key").GetString()!;
        ReadIssue read = new(dataKey, data.GetProperty("fingerprint").GetString());
        Assert.Equal(1, await CountAsync(await ActAsync("dismiss", new { issues = new[] { read } }), ct));
        Assert.Equal([hidden, deleted, kept], (await ReadAsync()).Select(RecordOf));
        Assert.Equal(1, await CountAsync(await ActAsync("restore", new { keys = new[] { dataKey } }), ct));
        Assert.Equal([hidden, deleted, kept, pedro], (await ReadAsync()).Select(RecordOf));

        Dictionary<Guid, string> keys = (await ReadAsync()).ToDictionary(RecordOf, i => i.GetProperty("key").GetString()!);
        await McpTestClient.CallOkAsync(mcp, "update_citation", $$$"""{"citationId": "{{{hidden}}}", "isPrivate": true}""", ct);
        Assert.Equal([deleted, kept, pedro], (await ReadAsync()).Select(RecordOf));

        await McpTestClient.CallOkAsync(mcp, "delete_citation", $$$"""{"citationId": "{{{deleted}}}"}""", ct);
        Assert.Equal([kept, pedro], (await ReadAsync()).Select(RecordOf));
        Assert.Equal(1, await CountAsync(await ActAsync("make-private", new { keys = new[] { keys[deleted], keys[kept] } }), ct));
        Assert.Equal([pedro], (await ReadAsync()).Select(RecordOf));
    }

    [Fact]
    public async Task Emptying_the_issues_and_checking_again_gives_the_same_list()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // A baptism before the birth, and a living person named on a citation. A new instance masks visitors.
        Guid pedro = await McpTestClient.CreatePersonAsync(mcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(mcp, "birth", "child", pedro, "1892", ct);
        await McpTestClient.AddFactAsync(mcp, "baptism", "child", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct);

        async Task<string> ResultsAsync(string state) =>
            (await WebTestClient.GetOkAsync(web, $"/api/issues?state={state}", ct)).GetProperty("results").GetRawText();

        JsonElement first = (await IssuesAsync(factory, web, ct))[0];
        ReadIssue read = new(first.GetProperty("key").GetString(), first.GetProperty("fingerprint").GetString());
        Assert.Equal(
            1,
            await CountAsync(await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/dismiss", new { issues = new[] { read } }, ct), ct));
        string open = await ResultsAsync("open");
        string dismissed = await ResultsAsync("dismissed");
        Assert.NotEqual("[]", open);
        Assert.NotEqual("[]", dismissed);

        await new TestDb(connectionString).ExecuteAsync("""DELETE FROM "Issues" """, ct);
        Assert.Equal("[]", await ResultsAsync("open"));
        Assert.Equal("[]", await ResultsAsync("dismissed"));

        await factory.CheckIssuesAsync(ct);
        Assert.Equal(open, await ResultsAsync("open"));
        Assert.Equal(dismissed, await ResultsAsync("dismissed"));
    }

    [Fact]
    public async Task A_record_with_an_open_privacy_issue_reads_the_same_to_visitors_and_viewers()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient visitor = WebTestClient.Anonymous(factory);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        Guid citation = (await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct))
            .GetProperty("citationId").GetGuid();

        async Task<string> ReadAsync(HttpClient reader) =>
            (await WebTestClient.GetOkAsync(reader, $"/api/citations/{citation}", ct)).GetRawText();

        string visitorBefore = await ReadAsync(visitor);
        string viewerBefore = await ReadAsync(viewerWeb);

        Assert.Equal("citation_about_living", Assert.Single(await IssuesAsync(factory, web, ct)).GetProperty("kind").GetString());

        Assert.Equal(visitorBefore, await ReadAsync(visitor));
        Assert.Equal(viewerBefore, await ReadAsync(viewerWeb));
    }

    [Fact]
    public async Task The_list_puts_privacy_first_and_filters_by_category()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // A baptism before the birth, and a living person named on a citation. A new instance masks visitors.
        Guid pedro = await McpTestClient.CreatePersonAsync(mcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(mcp, "birth", "child", pedro, "1892", ct);
        await McpTestClient.AddFactAsync(mcp, "death", "subject", pedro, "1950", ct);
        await McpTestClient.AddFactAsync(mcp, "baptism", "child", pedro, "1890", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct);
        await factory.CheckIssuesAsync(ct);

        async Task<string[]> CategoriesAsync(string query) =>
        [
            .. (await WebTestClient.GetOkAsync(web, $"/api/issues?{query}", ct)).GetProperty("results").EnumerateArray()
                .Select(i => i.GetProperty("category").GetString()!),
        ];

        Assert.Equal(["privacy", "data"], await CategoriesAsync(""));
        Assert.Equal(["privacy"], await CategoriesAsync("category=privacy"));
        Assert.Equal(["data"], await CategoriesAsync("category=data"));
        Assert.Equal(["privacy", "data"], await CategoriesAsync("category=data,privacy"));

        // Given with a kind, both have to match.
        Assert.Equal(["data"], await CategoriesAsync("category=data&kind=fact_before_birth"));
        Assert.Empty(await CategoriesAsync("category=privacy&kind=fact_before_birth"));
    }

    [Fact]
    public async Task The_counts_leave_out_dismissed_issues_and_answer_only_editors_and_admins()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient visitor = WebTestClient.Anonymous(factory);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // Two people baptised before they were born, and a living person named on a citation. A new instance masks visitors.
        async Task<Guid> BaptisedEarlyAsync(string name)
        {
            Guid person = await McpTestClient.CreatePersonAsync(mcp, name, ct);
            await McpTestClient.AddFactAsync(mcp, "death", "subject", person, "1950", ct);
            await McpTestClient.AddFactAsync(mcp, "birth", "child", person, "1892", ct);
            return await McpTestClient.AddFactAsync(mcp, "baptism", "child", person, "1890", ct);
        }

        Guid baptism = await BaptisedEarlyAsync("Pedro Reyes");
        await BaptisedEarlyAsync("Jose Santos");
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        await McpTestClient.CallOkAsync(
            mcp, "add_citation", $$$"""{"source": {"title": "Register"}, "citation": {}, "names": [{"ref": "a", "personId": "{{{ana}}}"}]}""", ct);

        async Task<(int Open, int OpenPrivacy)> CountsAsync(HttpClient reader)
        {
            JsonElement counts = await WebTestClient.GetOkAsync(reader, "/api/issues/counts", ct);
            return (counts.GetProperty("open").GetInt32(), counts.GetProperty("openPrivacy").GetInt32());
        }

        JsonElement[] issues = await IssuesAsync(factory, web, ct);
        Assert.Equal((3, 1), await CountsAsync(web));
        Assert.Equal((3, 1), await CountsAsync(adminWeb));

        JsonElement data = issues.First(i => i.GetProperty("records")[1].GetProperty("id").GetGuid() == baptism);
        ReadIssue read = new(data.GetProperty("key").GetString(), data.GetProperty("fingerprint").GetString());
        Assert.Equal(
            1,
            await CountAsync(await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/dismiss", new { issues = new[] { read } }, ct), ct));
        Assert.Equal((2, 1), await CountsAsync(web));

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(
                web, HttpMethod.Put, $"/api/facts/{baptism}", new { value = (string?)null, date = "1889", placeId = (Guid?)null }, ct)).StatusCode);
        await factory.CheckIssuesAsync(ct);
        Assert.Equal((3, 1), await CountsAsync(web));

        Assert.Equal(HttpStatusCode.Forbidden, (await viewerWeb.GetAsync("/api/issues/counts", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/issues/counts", ct)).StatusCode);
    }

    [Fact]
    public async Task The_list_is_narrowed_to_the_issues_that_show_on_a_record()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        await using McpClient mcp = await McpTestClient.ConnectAsync(factory, editorToken);

        // A father born after his child, a citation loaded twice, a citation naming living Ana and a source whose title
        // names her. A new instance masks visitors.
        async Task<Guid> BornAsync(string name, string born)
        {
            Guid person = await McpTestClient.CreatePersonAsync(mcp, name, ct);
            await McpTestClient.AddFactAsync(mcp, "death", "subject", person, "1960", ct);
            await McpTestClient.AddFactAsync(mcp, "birth", "child", person, born, ct);
            return person;
        }

        Guid child = await BornAsync("Rosa Reyes", "1885");
        Guid parent = await BornAsync("Jose Reyes", "1890");
        await McpTestClient.CallOkAsync(mcp, "create_relationship", $$$"""{"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}"}""", ct);

        async Task<JsonElement> LoadAsync(string title, string names) =>
            await McpTestClient.CallOkAsync(
                mcp, "add_citation", $$$"""{"source": {"title": "{{{title}}}"}, "citation": {}, "names": [{{{names}}}]}""", ct);

        async Task<Guid> CopiedAsync() =>
            (await McpTestClient.CallOkAsync(
                mcp,
                "add_citation",
                $$$"""
                {"source": {"title": "Baptisms"}, "citation": {"locator": "no. 4", "repositories": [{"repositoryName": "Archive", "url": "https://example.org/page/4"}]},
                 "names": [{"ref": "a", "personId": "{{{parent}}}", "nameAsWritten": "Jose"}]}
                """,
                ct)).GetProperty("citationId").GetGuid();

        Guid first = await CopiedAsync();
        Guid second = await CopiedAsync();
        Guid ana = await McpTestClient.CreatePersonAsync(mcp, "Ana Cruz", ct);
        Guid cited = (await LoadAsync("Register", $$$"""{"ref": "a", "personId": "{{{ana}}}"}""")).GetProperty("citationId").GetGuid();
        Guid source = (await LoadAsync("Letters of Ana Cruz", "")).GetProperty("sourceId").GetGuid();
        await factory.CheckIssuesAsync(ct);

        async Task<string[]> KindsOnAsync(string type, Guid id) =>
        [
            .. (await WebTestClient.GetOkAsync(web, $"/api/issues?recordType={type}&recordId={id}", ct))
                .GetProperty("results").EnumerateArray().Select(i => i.GetProperty("kind").GetString()!),
        ];

        Assert.Equal(["parent_not_older"], await KindsOnAsync("person", child));
        Assert.Equal(["parent_not_older"], await KindsOnAsync("person", parent));
        Assert.Equal(["duplicate_citation"], await KindsOnAsync("citation", first));
        Assert.Equal(["duplicate_citation"], await KindsOnAsync("citation", second));
        Assert.Equal(["citation_about_living"], await KindsOnAsync("citation", cited));
        Assert.Empty(await KindsOnAsync("person", ana));
        Assert.Equal(["living_name_in_text"], await KindsOnAsync("source", source));
        Assert.Empty(await KindsOnAsync("place", Guid.CreateVersion7()));

        foreach (string query in new[] { "recordType=person", $"recordId={child}", "recordType=person&recordId=rosa", $"recordType=fact&recordId={child}" })
        {
            HttpResponseMessage refused = await web.GetAsync($"/api/issues?{query}", ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    // Checks the tree and dismisses every open issue, which are as many as given.
    private static async Task DismissAllAsync(KapwaApiFactory factory, HttpClient web, int expected, CancellationToken ct)
    {
        ReadIssue[] issues =
        [
            .. (await IssuesAsync(factory, web, ct))
                .Select(i => new ReadIssue(i.GetProperty("key").GetString(), i.GetProperty("fingerprint").GetString())),
        ];
        Assert.Equal(expected, issues.Length);
        Assert.Equal(
            expected,
            await CountAsync(await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/issues/dismiss", new { issues }, ct), ct));
    }

    // How many issues an action says it acted on.
    private static async Task<int> CountAsync(HttpResponseMessage answer, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("count").GetInt32();
    }

    private static string Row(JsonElement issue) => string.Join(
        " | ",
        issue.GetProperty("kind").GetString(),
        issue.GetProperty("detail").GetString(),
        issue.GetProperty("record").GetProperty("type").GetString(),
        issue.GetProperty("untrusted").GetProperty("record").GetString(),
        string.Join(", ", issue.GetProperty("untrusted").GetProperty("people").EnumerateArray().Select(p => p.GetString())));

    [Fact]
    public async Task People_who_share_a_name_and_a_relative_are_listed_as_possible_duplicates()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FamilyTree tree = await FamilyTree.CreateAsync(postgres, ct);

        // A shared parent, whatever the type of each relationship.
        Guid[] siblings = [await tree.PersonAsync("José Cruz"), await tree.PersonAsync("jose cruz")];
        Guid parent = await tree.PersonAsync("Ana Parent");
        await tree.ParentAsync(parent, siblings[0]);
        await tree.ParentAsync(parent, siblings[1], "adopted");

        // A shared child.
        Guid[] parents = [await tree.PersonAsync("José Cruz"), await tree.PersonAsync("jose cruz")];
        Guid child = await tree.PersonAsync("Ben Child");
        await tree.ParentAsync(parents[0], child);
        await tree.ParentAsync(parents[1], child);

        // A shared wife.
        Guid[] husbands = [await tree.PersonAsync("José Cruz"), await tree.PersonAsync("jose cruz")];
        Guid wife = await tree.PersonAsync("Carla Wife");
        await tree.MarriageAsync(husbands[0], wife);
        await tree.MarriageAsync(husbands[1], wife);

        // A shared parent and a shared child.
        Guid[] both = [await tree.PersonAsync("Dolores Both"), await tree.PersonAsync("Dolores Both")];
        Guid grandparent = await tree.PersonAsync("Elena Grandparent");
        Guid grandchild = await tree.PersonAsync("Felipe Grandchild");
        foreach (Guid person in both)
        {
            await tree.ParentAsync(grandparent, person);
            await tree.ParentAsync(person, grandchild);
        }

        // The second name of the one is the first name of the other.
        Guid[] renamed = [await tree.PersonAsync("Gloria Reyes"), await tree.PersonAsync("Gloria Santos")];
        Guid mother = await tree.PersonAsync("Helen Mother");
        await tree.ParentAsync(mother, renamed[0]);
        await tree.ParentAsync(mother, renamed[1]);
        Assert.True((await WebTestClient.SendJsonAsync(
            tree.Web, HttpMethod.Post, $"/api/persons/{renamed[0]}/names", new { nameAsWritten = "Gloria Santos" }, ct)).IsSuccessStatusCode);

        Guid[][] pairs = [siblings, parents, husbands, both, renamed];
        JsonElement[] issues = Duplicates(await IssuesAsync(tree.Factory, tree.Web, ct));
        Assert.Equal(
            pairs.Select(pair => string.Join(", ", ById("person", pair))).Order(),
            issues.Select(i => string.Join(", ", Records(i))).Order());
        Assert.All(issues, i => Assert.Equal("data", i.GetProperty("category").GetString()));
        Assert.All(issues, i => Assert.Equal(Records(i)[0], $"person {i.GetProperty("record").GetProperty("id").GetGuid()}"));

        foreach (Guid[] pair in pairs)
        {
            foreach (Guid person in pair)
            {
                JsonElement shown = await WebTestClient.GetOkAsync(tree.Web, $"/api/issues?recordType=person&recordId={person}", ct);
                Assert.Equal(ById("person", pair), Records(Assert.Single(Duplicates(shown.GetProperty("results").EnumerateArray()))));
            }
        }
    }

    [Fact]
    public async Task People_are_not_possible_duplicates_without_a_shared_relative_or_when_their_dates_rule_it_out()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FamilyTree tree = await FamilyTree.CreateAsync(postgres, ct);

        async Task<Guid[]> SiblingsAsync(string name)
        {
            Guid[] pair = [await tree.PersonAsync(name), await tree.PersonAsync(name)];
            Guid mother = await tree.PersonAsync($"Mother of {name}");
            await tree.ParentAsync(mother, pair[0]);
            await tree.ParentAsync(mother, pair[1]);
            return pair;
        }

        // No relative in common.
        await tree.PersonAsync("Alone Cruz");
        await tree.PersonAsync("Alone Cruz");

        // The only shared parent is through a disproven relationship.
        Guid disprovenParent = await tree.PersonAsync("Disproven Parent");
        await tree.ParentAsync(disprovenParent, await tree.PersonAsync("Disproven Cruz"));
        await tree.ParentAsync(disprovenParent, await tree.PersonAsync("Disproven Cruz"), status: "disproven");

        // The father of one is the husband of the other, which is no relative in common.
        Guid man = await tree.PersonAsync("Simon Man");
        await tree.ParentAsync(man, await tree.PersonAsync("Maria Cruz"));
        await tree.MarriageAsync(man, await tree.PersonAsync("Maria Cruz"));

        Guid[] born = await SiblingsAsync("Born Cruz");
        await tree.DateAsync(born[0], "birth", "1890");
        await tree.DateAsync(born[1], "birth", "1893");
        Guid[] died = await SiblingsAsync("Died Cruz");
        await tree.DateAsync(died[0], "death", "1920");
        await tree.DateAsync(died[1], "death", "1950");
        Guid[] before = await SiblingsAsync("Before Cruz");
        await tree.DateAsync(before[0], "death", "1880");
        await tree.DateAsync(before[1], "birth", "1885");

        // About 1890 may be 1893.
        Guid[] about = await SiblingsAsync("About Cruz");
        await tree.DateAsync(about[0], "birth", "abt 1890");
        await tree.DateAsync(about[1], "birth", "1893");

        JsonElement issue = Assert.Single(Duplicates(await IssuesAsync(tree.Factory, tree.Web, ct)));
        Assert.Equal(ById("person", about), Records(issue));
    }

    [Fact]
    public async Task A_dismissed_possible_duplicate_reopens_when_a_name_or_date_changes_and_not_when_a_relative_does()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FamilyTree tree = await FamilyTree.CreateAsync(postgres, ct);

        Guid first = await tree.PersonAsync("Rosa Cruz");
        Guid second = await tree.PersonAsync("Rosa Cruz");
        Guid mother = await tree.PersonAsync("Maria Mother");
        await tree.ParentAsync(mother, first);
        await tree.ParentAsync(mother, second);

        async Task<int> OpenAsync() => Duplicates(await IssuesAsync(tree.Factory, tree.Web, ct)).Length;

        async Task NameAsync(Guid person) =>
            Assert.True((await WebTestClient.SendJsonAsync(
                tree.Web, HttpMethod.Post, $"/api/persons/{person}/names", new { nameAsWritten = "Rosa Santos" }, ct)).IsSuccessStatusCode);

        await DismissAllAsync(tree.Factory, tree.Web, 1, ct);
        Assert.Equal(0, await OpenAsync());
        Guid father = await tree.PersonAsync("Jose Father");
        await tree.ParentAsync(father, first);
        await tree.ParentAsync(father, second);
        Assert.Equal(0, await OpenAsync());

        await tree.DateAsync(first, "birth", "1890");
        Assert.Equal(1, await OpenAsync());

        await DismissAllAsync(tree.Factory, tree.Web, 1, ct);
        Assert.Equal(0, await OpenAsync());
        await NameAsync(first);
        Assert.Equal(0, await OpenAsync());
        await NameAsync(second);
        Assert.Equal(1, await OpenAsync());
    }

    [Fact]
    public async Task Merging_two_duplicated_children_lists_their_fathers_and_ends_their_own_issue()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using FamilyTree tree = await FamilyTree.CreateAsync(postgres, ct);

        Guid[] children = [await tree.PersonAsync("Rosa Cruz"), await tree.PersonAsync("Rosa Cruz")];
        Guid[] fathers = [await tree.PersonAsync("Juan Cruz"), await tree.PersonAsync("Juan Cruz")];
        Guid mother = await tree.PersonAsync("Maria Mother");
        for (int i = 0; i < 2; i++)
        {
            await tree.ParentAsync(mother, children[i]);
            await tree.ParentAsync(fathers[i], children[i]);
        }

        Assert.Equal(ById("person", children), Records(Assert.Single(Duplicates(await IssuesAsync(tree.Factory, tree.Web, ct)))));

        JsonElement preview = await WebTestClient.GetOkAsync(tree.Web, $"/api/persons/{children[0]}/merge-preview?into={children[1]}", ct);
        HttpResponseMessage merged = await WebTestClient.SendJsonAsync(
            tree.Web, HttpMethod.Post, $"/api/persons/{children[0]}/merge",
            new { intoPersonId = children[1], fingerprint = preview.GetProperty("fingerprint").GetString() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, merged.StatusCode);

        Assert.Equal(ById("person", fathers), Records(Assert.Single(Duplicates(await IssuesAsync(tree.Factory, tree.Web, ct)))));
    }

    private static JsonElement[] Duplicates(IEnumerable<JsonElement> issues) =>
        [.. issues.Where(i => i.GetProperty("kind").GetString() == "possible_duplicate_people")];

    // Adds a person already in the tree as a relative from another's page, and gives the ID of what that wrote.
    private static async Task<Guid> RelativeAsync(
        HttpClient web, Guid page, string relation, Guid personId, string written, CancellationToken ct, string? factType = null)
    {
        HttpResponseMessage added = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{page}/relatives", new { relation, personId, factType }, ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        return (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty(written).GetGuid();
    }

    // The records an issue names, each by its type and ID.
    private static string[] Records(JsonElement issue) =>
    [
        .. issue.GetProperty("records").EnumerateArray()
            .Select(r => $"{r.GetProperty("type").GetString()} {r.GetProperty("id").GetGuid()}"),
    ];

    // Records of one type as an issue names them, in the order of their IDs.
    private static string[] ById(string type, params Guid[] ids) => [.. ids.Order().Select(id => $"{type} {id}")];

    // The open issues, as a check of the tree as it is now lists them.
    private static async Task<JsonElement[]> IssuesAsync(KapwaApiFactory factory, HttpClient web, CancellationToken ct)
    {
        await factory.CheckIssuesAsync(ct);
        return [.. (await WebTestClient.GetOkAsync(web, "/api/issues", ct)).GetProperty("results").EnumerateArray()];
    }

    // An empty tree, an editor signed in to it, and what they add.
    private sealed class FamilyTree(KapwaApiFactory factory, HttpClient web, AsyncServiceScope scope, Actor actor, CancellationToken ct)
        : IAsyncDisposable
    {
        private readonly TestCreates _creates = new(scope.ServiceProvider);

        public KapwaApiFactory Factory => factory;

        public HttpClient Web => web;

        public static async Task<FamilyTree> CreateAsync(PostgresFixture postgres, CancellationToken ct)
        {
            KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
            (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
            return new FamilyTree(
                factory, await WebTestClient.SignedInAsync(factory, editor.Id), factory.Services.CreateAsyncScope(),
                new Actor(editor.Id, editor.UserName!, "test"), ct);
        }

        public async Task<Guid> PersonAsync(string name) => (await _creates.PersonAsync(actor, new NewPerson(name, "unknown"), ct)).PersonId;

        public Task ParentAsync(Guid parent, Guid child, string? type = null, string? status = null) =>
            _creates.RelationshipAsync(actor, new NewRelationship(parent, child, type, status), ct);

        public Task MarriageAsync(Guid first, Guid second) =>
            _creates.FactAsync(actor, new NewFact("marriage", [new(first, "spouse"), new(second, "spouse")]), ct);

        public Task DateAsync(Guid person, string type, string date) =>
            _creates.FactAsync(actor, new NewFact(type, [new(person, type == "birth" ? "child" : "subject")], Date: date), ct);

        public async ValueTask DisposeAsync()
        {
            await scope.DisposeAsync();
            web.Dispose();
            await factory.DisposeAsync();
        }
    }
}
