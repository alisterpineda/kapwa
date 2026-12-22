using System.Net;
using System.Net.Http.Json;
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
    public async Task A_note_that_leads_to_a_protected_person_is_withheld_whole()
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
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // Maria is living (born 1975); Jose, her parent, is deceased. The citation names both.
        Guid maria;
        Guid jose;
        Guid birth;
        Guid relationship;
        Guid citation = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            IServiceProvider services = scope.ServiceProvider;
            Actor actor = new(editor.Id, editor.UserName!, "test");
            TestCreates creates = new(services);
            maria = (await creates.PersonAsync(actor, new NewPerson("Maria Santos", "female"), ct)).PersonId;
            jose = (await creates.PersonAsync(actor, new NewPerson("Jose Santos", "male"), ct)).PersonId;
            birth = (await creates.FactAsync(actor, new NewFact("birth", [new NewFactParticipant(maria, "child")], Date: "1975"), ct)).FactId;
            await creates.FactAsync(actor, new NewFact("death", [new NewFactParticipant(jose, "subject")], Date: "1990"), ct);
            relationship = (await creates.RelationshipAsync(actor, new NewRelationship(jose, maria), ct)).RelationshipId;
            await TestWrites.RunAsync(
                services,
                actor,
                async (writes, token) =>
                {
                    Guid source = await writes.CreateSourceAsync("Baptism register", null, null, token);
                    citation = await writes.CreateCitationAsync(source, new CitationValues("Book 3, no. 12", null, "1975", null), token);
                    await writes.CreateCitationNameAsync(citation, 0, "Maria Santos", null, null, maria, token);
                    await writes.CreateCitationNameAsync(citation, 1, "Jose Santos", null, null, jose, token);
                },
                ct);
        }

        Task<Guid> NoteAsync(string title, params object[] links) =>
            WebTestClient.CreateAsync(editorWeb, "/api/research-notes", new { title, links }, ct);

        Guid byPerson = await NoteAsync("Where is Maria now?", new { personId = maria });
        Guid byFact = await NoteAsync("Was she born at home?", new { factId = birth });
        Guid byRelationship = await NoteAsync("Is Jose her father?", new { relationshipId = relationship });
        Guid byCitation = await NoteAsync("Who wrote the entry?", new { citationId = citation });
        Guid open = await NoteAsync("When did Jose die?", new { personId = jose }, new { noteId = byPerson });
        // The same kind of link held by the withheld note instead.
        HttpResponseMessage linked = await WebTestClient.SendJsonAsync(
            editorWeb, HttpMethod.Post, $"/api/research-notes/{byFact}/links", new { links = new[] { new { noteId = open } } }, ct);
        Assert.Equal(HttpStatusCode.OK, linked.StatusCode);
        Guid[] withheld = [byPerson, byFact, byRelationship, byCitation];

        async Task<Guid[]> LinkedNotesAsync(HttpClient web) =>
            (await WebTestClient.GetOkAsync(web, $"/api/research-notes/{open}", ct)).GetProperty("notes").EnumerateArray()
                .Select(n => n.GetProperty("noteId").GetGuid())
                .ToArray();

        async Task AssertReadsAllAsync(HttpClient web)
        {
            foreach (Guid id in withheld)
            {
                await WebTestClient.GetOkAsync(web, $"/api/research-notes/{id}", ct);
            }

            Assert.Equal(new[] { byPerson, byFact }, await LinkedNotesAsync(web));
        }

        async Task AssertWithheldAsync(HttpClient web, Guid id)
        {
            HttpResponseMessage response = await web.GetAsync($"/api/research-notes/{id}", ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("research_note_not_found", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        // Every checkbox on: protection still withholds the notes.
        foreach (string level in new[] { "masked", "hidden" })
        {
            object viewers = Audience(
                level, givenName: "full", facts: true, relationships: true, photo: true, notes: true, externalIds: true, citationsInFull: true);
            Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), viewers, ct)).StatusCode);

            foreach (Guid id in withheld)
            {
                await AssertWithheldAsync(viewerWeb, id);
            }

            Assert.Empty(await LinkedNotesAsync(viewerWeb));
            await AssertReadsAllAsync(editorWeb);
            await AssertReadsAllAsync(adminWeb);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await PutLivingAsync(adminWeb, Audience("visible"), Audience("visible"), ct)).StatusCode);
        await AssertReadsAllAsync(viewerWeb);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await SetVisitorsAsync(adminWeb, Audience("masked"), ct);
        await AssertWithheldAsync(anonymous, byPerson);
        Assert.Empty(await LinkedNotesAsync(anonymous));
        await AssertReadsAllAsync(editorWeb);
    }

    [Fact]
    public async Task The_palette_search_finds_notes_by_text_and_leaves_out_withheld_ones()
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
        Guid withheld = await WebTestClient.CreateAsync(
            editorWeb, "/api/research-notes", new { title = "Where now?", text = "The Parola neighbours may know.", links = new[] { new { personId = maria } } }, ct);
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
        Assert.Equal(new[] { withheld, open }, all);
        Assert.False(allTruncated);

        (Guid[] one, bool oneTruncated) = await FindAsync(editorWeb, "&limit=1");
        Assert.Equal(new[] { withheld }, one);
        Assert.True(oneTruncated);

        (Guid[] seen, bool seenTruncated) = await FindAsync(viewerWeb, "&limit=1");
        Assert.Equal(new[] { open }, seen);
        Assert.False(seenTruncated);

        JsonElement hit = (await WebTestClient.GetOkAsync(viewerWeb, "/api/search/all?q=parola", ct))
            .GetProperty("researchNotes").GetProperty("results")[0];
        Assert.Equal("Baptism search", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }
}
