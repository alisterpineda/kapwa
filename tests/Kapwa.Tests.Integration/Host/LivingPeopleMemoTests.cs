using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class LivingPeopleMemoTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_memo_about_a_living_person_is_read_with_the_person_masked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Maria is living (born 1975); Jose, her parent, and Pedro, her spouse, are deceased. The citation names her and Jose.
        Guid maria;
        Guid jose;
        Guid pedro;
        Guid birth;
        Guid marriage;
        Guid relationship;
        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            maria = (await creates.PersonAsync(
                actor, new NewPerson("Maria Santos", "female", [new NewNamePart("given", "Maria"), new NewNamePart("surname", "Santos")]), ct)).PersonId;
            jose = (await creates.PersonAsync(actor, new NewPerson("Jose Santos", "male"), ct)).PersonId;
            pedro = (await creates.PersonAsync(actor, new NewPerson("Pedro Reyes", "male"), ct)).PersonId;
            birth = (await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "3 Mar 1975"), ct)).FactId;
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(jose, "subject")], Date: "1990"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(pedro, "subject")], Date: "2010"), ct);
            marriage = (await creates.FactAsync(
                actor,
                new NewFact("marriage", [new NewFactParticipant(maria, "spouse"), new NewFactParticipant(pedro, "spouse")], Date: "1999", Value: "religious"),
                ct)).FactId;
            relationship = (await creates.RelationshipAsync(actor, new NewRelationship(jose, maria), ct)).RelationshipId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync(new("Baptism register"), token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", null, "1975", null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", null, null, maria, token);
                    await writes.CreateCitationNameAsync(citation, 1, "Jose Santos", null, null, jose, token);
                },
                ct);
        }

        Task<Guid> MemoAsync(string title, params object[] links) =>
            WebTestClient.CreateAsync(editorWeb, "/api/memos", new { title, links }, ct);

        Guid byPerson = await MemoAsync("Where is she now?", new { personId = maria });
        Guid byFact = await MemoAsync("Was she born at home?", new { factId = birth });
        Guid byRelationship = await MemoAsync("Is Jose her parent?", new { relationshipId = relationship });
        Guid byCitation = await MemoAsync("Who wrote the entry?", new { citationId = citation });
        Guid byMarriage = await MemoAsync("Where did they marry?", new { factId = marriage });
        Guid open = await MemoAsync("When did Jose die?", new { personId = jose }, new { memoId = byPerson });

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetPublicAsync(adminWeb, Audience("masked"), ct);

        Task<JsonElement> ReadAsync(HttpClient web, Guid id) => WebTestClient.GetOkAsync(web, $"/api/memos/{id}", ct);

        async Task<Guid[]> ListedAsync(HttpClient web, string query = "") =>
            (await WebTestClient.GetOkAsync(web, $"/api/memos/list?sort=added&dir=asc&{query}", ct)).GetProperty("results")
                .EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();

        async Task<Guid[]> ListedFactsAsync(HttpClient web) =>
            (await WebTestClient.GetOkAsync(web, "/api/memos/list?sort=added&dir=asc", ct)).GetProperty("results")
                .EnumerateArray().SelectMany(r => r.GetProperty("factIds").EnumerateArray().Select(f => f.GetGuid())).ToArray();

        JsonElement person = await ReadAsync(anonymous, byPerson);
        Assert.Equal("Living Santos", person.GetProperty("people")[0].GetProperty("person").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement related = await ReadAsync(anonymous, byRelationship);
        Assert.Equal(
            "Living Santos",
            related.GetProperty("relationships")[0].GetProperty("child").GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty((await ReadAsync(anonymous, byFact)).GetProperty("facts").EnumerateArray());
        Assert.Single((await ReadAsync(anonymous, byCitation)).GetProperty("citations").EnumerateArray());

        JsonElement shared = (await ReadAsync(anonymous, byMarriage)).GetProperty("facts")[0];
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("date").ValueKind);
        Assert.Equal(JsonValueKind.Null, shared.GetProperty("untrusted").GetProperty("value").ValueKind);
        Assert.Equal(
            ["Living Santos", "Pedro Reyes"],
            shared.GetProperty("participants").EnumerateArray()
                .Select(p => p.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()!).Order());

        foreach (Guid id in new[] { byPerson, byFact, byRelationship, byCitation, byMarriage, open })
        {
            string body = (await ReadAsync(anonymous, id)).GetRawText();
            Assert.DoesNotContain("Maria", body);
            if (id != byCitation)
            {
                Assert.DoesNotContain("Mar 1975", body);
                Assert.DoesNotContain("1975-03", body);
            }
        }

        Assert.Equal([byPerson, byFact, byRelationship, byCitation, byMarriage, open], await ListedAsync(anonymous));
        Assert.Empty(await ListedAsync(anonymous, $"personId={maria}"));
        Assert.Equal([byPerson, byFact, byRelationship, byMarriage], await ListedAsync(editorWeb, $"personId={maria}"));
        Assert.Equal([marriage], await ListedFactsAsync(anonymous));
        Assert.Equal([birth, marriage], await ListedFactsAsync(editorWeb));
    }

    [Fact]
    public async Task A_memo_on_a_shared_military_service_hides_its_force_unit_and_rank()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Maria is living, born 1975, and shares a service with Jose, who died in 1990.
        Guid service = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            Guid maria = (await creates.PersonAsync(actor, new NewPerson("Maria Santos", "female"), ct)).PersonId;
            Guid jose = (await creates.PersonAsync(actor, new NewPerson("Jose Santos", "male"), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct);
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(jose, "subject")], Date: "1990"), ct);

            // Only a direct write gives a service two subjects.
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    service = await writes.CreateFactAsync(
                        "military_service", null, new FactTypeFields("Test Force", "Test Unit", "Test Rank"), null, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(service, maria, "subject", null, token);
                    await writes.CreateFactParticipantAsync(service, jose, "subject", null, token);
                },
                ct);
        }

        Guid memo = await WebTestClient.CreateAsync(editorWeb, "/api/memos", new { title = "Which unit?", links = new[] { new { factId = service } } }, ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetPublicAsync(adminWeb, Audience("masked"), ct);

        async Task<(string? Force, string? Unit, string? Rank)> TextsAsync(HttpClient web)
        {
            JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/memos/{memo}", ct);
            JsonElement untrusted = Assert.Single(read.GetProperty("facts").EnumerateArray()).GetProperty("untrusted");
            return (
                untrusted.GetProperty("militaryForce").GetString(),
                untrusted.GetProperty("unit").GetString(),
                untrusted.GetProperty("rank").GetString());
        }

        Assert.Equal(("Test Force", "Test Unit", "Test Rank"), await TextsAsync(editorWeb));
        Assert.Equal((null, null, null), await TextsAsync(anonymous));
    }

    [Fact]
    public async Task An_audience_with_memos_off_gets_none_anywhere()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string editorToken, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string guestToken, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        await using McpClient editorMcp = await McpTestClient.ConnectAsync(factory, editorToken);
        await using McpClient guestMcp = await McpTestClient.ConnectAsync(factory, guestToken);

        Guid person = await McpTestClient.CreatePersonAsync(editorMcp, "Pedro Reyes", ct);
        await McpTestClient.AddFactAsync(editorMcp, "death", "subject", person, "1900", ct);
        Guid memo = await WebTestClient.CreateAsync(
            editorWeb, "/api/memos", new { title = "Wombat theory", links = new[] { new { personId = person } } }, ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);

        async Task AssertReadsAsync(HttpClient web, bool reads)
        {
            Assert.Equal(reads ? HttpStatusCode.OK : HttpStatusCode.NotFound, (await web.GetAsync($"/api/memos/{memo}", ct)).StatusCode);
            foreach (string url in new[] { "/api/memos/list", $"/api/memos/list?personId={person}" })
            {
                Assert.Equal(reads ? 1 : 0, (await WebTestClient.GetOkAsync(web, url, ct)).GetProperty("total").GetInt32());
            }

            JsonElement found = (await WebTestClient.GetOkAsync(web, "/api/search/all?q=wombat", ct)).GetProperty("memos");
            Assert.Equal(reads ? 1 : 0, found.GetProperty("results").GetArrayLength());
        }

        // The defaults: neither the public nor guests read memos.
        await AssertReadsAsync(anonymous, false);
        await AssertReadsAsync(guestWeb, false);

        // Guests are given them, and the public is still not.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(adminWeb, Audience("masked", sourceFiles: false, memos: false), Audience("masked"), ct)).StatusCode);
        await AssertReadsAsync(anonymous, false);
        await AssertReadsAsync(guestWeb, true);

        // The switch is its own, also where living people are Visible.
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(adminWeb, Audience("visible"), Audience("visible", memos: false), ct)).StatusCode);
        await AssertReadsAsync(anonymous, true);
        await AssertReadsAsync(guestWeb, false);
        await McpTestClient.AssertRefusedAsync(guestMcp, "get_memo", $$$"""{"memoId": "{{{memo}}}"}""", "memo_not_found", ct);
        Assert.Equal(0, (await McpTestClient.CallOkAsync(guestMcp, "find_memos", "{}", ct)).GetProperty("total").GetInt32());

        // Settings sent without it open no memos.
        object without = new { level = "visible", sourceFiles = true };
        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, without, without, ct)).StatusCode);
        await AssertReadsAsync(anonymous, false);
        await AssertReadsAsync(editorWeb, true);
    }

    [Fact]
    public async Task The_palette_search_finds_memos_by_text_and_leaves_out_private_ones()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);

        // A person born 1975 is living.
        Guid maria;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(scope.ServiceProvider);
            maria = (await creates.PersonAsync(actor, new NewPerson("Maria Santos", "female"), ct)).PersonId;
            await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct);
        }

        Guid open = await WebTestClient.CreateAsync(
            editorWeb, "/api/memos", new { title = "Baptism search", text = "Looked through the parola register." }, ct);
        Guid living = await WebTestClient.CreateAsync(
            editorWeb, "/api/memos", new { title = "Where now?", text = "The Parola neighbours may know.", links = new[] { new { personId = maria } } }, ct);
        Guid hidden = await WebTestClient.CreateAsync(
            editorWeb, "/api/memos", new { title = "Family talk", text = "Asked about the parola.", isPrivate = true }, ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(adminWeb, Audience("visible"), Audience("masked"), ct)).StatusCode);

        async Task<(Guid[] Ids, bool Truncated)> FindAsync(HttpClient web, string rest = "")
        {
            JsonElement group = (await WebTestClient.GetOkAsync(web, $"/api/search/all?q=parola{rest}", ct)).GetProperty("memos");
            Assert.Equal("memo", group.GetProperty("kind").GetString());
            return (
                group.GetProperty("results").EnumerateArray().Select(h => h.GetProperty("id").GetGuid()).ToArray(),
                group.GetProperty("truncated").GetBoolean());
        }

        (Guid[] all, bool allTruncated) = await FindAsync(editorWeb);
        Assert.Equal(new[] { hidden, living, open }, all);
        Assert.False(allTruncated);

        (Guid[] one, bool oneTruncated) = await FindAsync(editorWeb, "&limit=1");
        Assert.Equal(new[] { hidden }, one);
        Assert.True(oneTruncated);

        (Guid[] seen, bool seenTruncated) = await FindAsync(guestWeb);
        Assert.Equal(new[] { living, open }, seen);
        Assert.False(seenTruncated);

        JsonElement hit = (await WebTestClient.GetOkAsync(guestWeb, "/api/search/all?q=parola", ct))
            .GetProperty("memos").GetProperty("results")[0];
        Assert.Equal("Where now?", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }
}
