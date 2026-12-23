using System.Net;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

using static Kapwa.Tests.Integration.Support.LivingSettings;

namespace Kapwa.Tests.Integration.Host;

public class LivingPeopleResearchNoteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_note_about_a_living_person_is_read_with_the_person_masked()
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

        Task<Guid> NoteAsync(string title, params object[] links) =>
            WebTestClient.CreateAsync(editorWeb, "/api/research-notes", new { title, links }, ct);

        Guid byPerson = await NoteAsync("Where is she now?", new { personId = maria });
        Guid byFact = await NoteAsync("Was she born at home?", new { factId = birth });
        Guid byRelationship = await NoteAsync("Is Jose her parent?", new { relationshipId = relationship });
        Guid byCitation = await NoteAsync("Who wrote the entry?", new { citationId = citation });
        Guid byMarriage = await NoteAsync("Where did they marry?", new { factId = marriage });
        Guid open = await NoteAsync("When did Jose die?", new { personId = jose }, new { noteId = byPerson });

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);

        Task<JsonElement> ReadAsync(HttpClient web, Guid id) => WebTestClient.GetOkAsync(web, $"/api/research-notes/{id}", ct);

        async Task<Guid[]> ListedAsync(HttpClient web, string query = "") =>
            (await WebTestClient.GetOkAsync(web, $"/api/research-notes/list?sort=added&dir=asc&{query}", ct)).GetProperty("results")
                .EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToArray();

        async Task<Guid[]> ListedFactsAsync(HttpClient web) =>
            (await WebTestClient.GetOkAsync(web, "/api/research-notes/list?sort=added&dir=asc", ct)).GetProperty("results")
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
    public async Task The_palette_search_finds_notes_by_text_and_leaves_out_private_ones()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);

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
            editorWeb, "/api/research-notes", new { title = "Baptism search", text = "Looked through the parola register." }, ct);
        Guid living = await WebTestClient.CreateAsync(
            editorWeb, "/api/research-notes", new { title = "Where now?", text = "The Parola neighbours may know.", links = new[] { new { personId = maria } } }, ct);
        Guid hidden = await WebTestClient.CreateAsync(
            editorWeb, "/api/research-notes", new { title = "Family talk", text = "Asked about the parola.", isPrivate = true }, ct);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await PutLivingAsync(adminWeb, Audience("visible"), Audience("masked"), ct)).StatusCode);

        async Task<(Guid[] Ids, bool Truncated)> FindAsync(HttpClient web, string rest = "")
        {
            JsonElement group = (await WebTestClient.GetOkAsync(web, $"/api/search/all?q=parola{rest}", ct)).GetProperty("researchNotes");
            Assert.Equal("research_note", group.GetProperty("kind").GetString());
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

        (Guid[] seen, bool seenTruncated) = await FindAsync(viewerWeb);
        Assert.Equal(new[] { living, open }, seen);
        Assert.False(seenTruncated);

        JsonElement hit = (await WebTestClient.GetOkAsync(viewerWeb, "/api/search/all?q=parola", ct))
            .GetProperty("researchNotes").GetProperty("results")[0];
        Assert.Equal("Where now?", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }
}
