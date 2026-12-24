using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;
using Kapwa.Core.Services;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class MemoTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_memo_link_has_exactly_one_target_and_a_number_only_for_a_citation()
    {
        TestDatabase database = await postgres.CreateMigratedDatabaseAsync();
        CancellationToken ct = TestContext.Current.CancellationToken;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Person person = new() { Sex = Vocabulary.Male, CreatedAt = now };
        Source source = new() { Title = "Source A", CreatedAt = now };
        Citation first = new() { SourceId = source.Id, Locator = "no. 1", CreatedAt = now };
        Citation second = new() { SourceId = source.Id, Locator = "no. 2", CreatedAt = now };
        Memo memo = new() { Title = "Who were the parents?", CreatedAt = now };

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            db.Persons.Add(person);
            db.Sources.Add(source);
            db.Citations.AddRange(first, second);
            db.Memos.Add(memo);
            await db.SaveChangesAsync(ct);
        }

        MemoLink Link() => new() { MemoId = memo.Id, CreatedAt = now };

        async Task SaveAsync(MemoLink link)
        {
            await using KapwaDbContext db = database.CreateDbContext();
            db.MemoLinks.Add(link);
            await db.SaveChangesAsync(ct);
        }

        Task RefusedAsync(MemoLink link) => Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(link));

        MemoLink noTarget = Link();
        await RefusedAsync(noTarget);

        MemoLink twoTargets = Link();
        twoTargets.PersonId = person.Id;
        twoTargets.SourceId = source.Id;
        await RefusedAsync(twoTargets);

        MemoLink unnumberedCitation = Link();
        unnumberedCitation.CitationId = first.Id;
        await RefusedAsync(unnumberedCitation);

        MemoLink numberedPerson = Link();
        numberedPerson.PersonId = person.Id;
        numberedPerson.Number = 1;
        await RefusedAsync(numberedPerson);

        MemoLink itself = Link();
        itself.LinkedMemoId = memo.Id;
        await RefusedAsync(itself);

        MemoLink personLink = Link();
        personLink.PersonId = person.Id;
        await SaveAsync(personLink);

        MemoLink citationLink = Link();
        citationLink.CitationId = first.Id;
        citationLink.Number = 1;
        await SaveAsync(citationLink);

        // A record is linked once while its link lives.
        MemoLink personAgain = Link();
        personAgain.PersonId = person.Id;
        await RefusedAsync(personAgain);

        await using (KapwaDbContext db = database.CreateDbContext())
        {
            (await db.MemoLinks.SingleAsync(l => l.Id == citationLink.Id, ct)).DeletedAt = now;
            await db.SaveChangesAsync(ct);
        }

        // A deleted link keeps its number taken, but not its target.
        MemoLink takenNumber = Link();
        takenNumber.CitationId = second.Id;
        takenNumber.Number = 1;
        await RefusedAsync(takenNumber);

        MemoLink nextNumber = Link();
        nextNumber.CitationId = second.Id;
        nextNumber.Number = 2;
        await SaveAsync(nextNumber);

        MemoLink linkedAgain = Link();
        linkedAgain.CitationId = first.Id;
        linkedAgain.Number = 3;
        await SaveAsync(linkedAgain);
    }

    [Fact]
    public async Task A_memo_is_created_changed_and_deleted_and_audited()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);

        Guid id = await WebTestClient.CreateAsync(
            web, "/api/memos", new { title = "Who were the parents?", text = "Not yet known.", date = "1891", state = "open" }, ct);

        JsonElement memo = await WebTestClient.GetOkAsync(web, $"/api/memos/{id}", ct);
        Assert.Equal(id, memo.GetProperty("id").GetGuid());
        Assert.Equal("Who were the parents?", memo.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Not yet known.", memo.GetProperty("untrusted").GetProperty("text").GetString());
        Assert.Equal("1891", memo.GetProperty("date").GetString());
        Assert.Equal("open", memo.GetProperty("state").GetString());
        Assert.Equal(1, memo.GetProperty("nextCitationNumber").GetInt32());
        foreach (string links in new[] { "people", "facts", "relationships", "citations", "sources", "repositories", "memos" })
        {
            Assert.Empty(memo.GetProperty(links).EnumerateArray());
        }

        HttpResponseMessage changed = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/memos/{id}", new { title = "Parents of Ana" }, ct);
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);

        async Task AssertChangedMemoAsync()
        {
            JsonElement stored = await WebTestClient.GetOkAsync(web, $"/api/memos/{id}", ct);
            Assert.Equal("Parents of Ana", stored.GetProperty("untrusted").GetProperty("title").GetString());
            Assert.Equal(JsonValueKind.Null, stored.GetProperty("untrusted").GetProperty("text").ValueKind);
            Assert.Equal(JsonValueKind.Null, stored.GetProperty("date").ValueKind);
            Assert.Equal(JsonValueKind.Null, stored.GetProperty("state").ValueKind);
        }

        await AssertChangedMemoAsync();

        foreach ((object body, string code) in new (object, string)[]
        {
            (new { title = " ", text = "x" }, "invalid_text"),
            (new { title = "Other", state = "done" }, "invalid_value"),
            (new { title = "Other", date = "soon" }, "invalid_date"),
        })
        {
            HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/memos/{id}", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal(code, (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
            await AssertChangedMemoAsync();
        }

        HttpResponseMessage forbidden = await WebTestClient.SendJsonAsync(
            viewerWeb, HttpMethod.Post, "/api/memos", new { title = "A viewer's memo" }, ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        HttpResponseMessage deleted = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/memos/{id}", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            List<AuditOperationType> operations = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries
                .Where(e => e.RecordType == "memo" && e.RecordId == id)
                .OrderBy(e => e.VersionAfter)
                .Select(e => e.OperationType)
                .ToListAsync(ct);
            Assert.Equal([AuditOperationType.Create, AuditOperationType.Update, AuditOperationType.Delete], operations);
        }

        HttpResponseMessage gone = await web.GetAsync($"/api/memos/{id}", ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal("memo_not_found", (await gone.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_memo_links_to_every_kind_once_and_never_reuses_a_citation_number()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Records records = await SeedAsync(factory, editor, ct);

        Guid other = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Parish search", date = "1891", state = "closed" }, ct);
        Guid id = await WebTestClient.CreateAsync(
            web,
            "/api/memos",
            new
            {
                title = "Who were the parents?",
                links = new object[]
                {
                    new { personId = records.Child },
                    new { factId = records.Fact },
                    new { relationshipId = records.Relationship },
                    new { sourceId = records.Source },
                    new { repositoryId = records.Repository },
                    new { memoId = other },
                    new { citationId = records.FirstCitation },
                    new { citationId = records.SecondCitation },
                },
            },
            ct);

        Task<JsonElement> ReadAsync(Guid memoId) => WebTestClient.GetOkAsync(web, $"/api/memos/{memoId}", ct);
        static JsonElement Only(JsonElement memo, string links) => Assert.Single(memo.GetProperty(links).EnumerateArray());
        static (int Number, Guid CitationId)[] Citations(JsonElement memo) =>
            memo.GetProperty("citations").EnumerateArray()
                .Select(c => (c.GetProperty("number").GetInt32(), c.GetProperty("citationId").GetGuid()))
                .ToArray();

        JsonElement memo = await ReadAsync(id);
        JsonElement person = Only(memo, "people").GetProperty("person");
        Assert.Equal(records.Child, person.GetProperty("personId").GetGuid());
        Assert.Equal("Ana Cruz", person.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement fact = Only(memo, "facts");
        Assert.Equal(records.Fact, fact.GetProperty("factId").GetGuid());
        Assert.Equal("occupation", fact.GetProperty("type").GetString());
        Assert.Equal("1891", fact.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("Weaver", fact.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.Equal(records.Child, Assert.Single(fact.GetProperty("participants").EnumerateArray()).GetProperty("personId").GetGuid());

        JsonElement relationship = Only(memo, "relationships");
        Assert.Equal(records.Relationship, relationship.GetProperty("relationshipId").GetGuid());
        Assert.Equal("birth", relationship.GetProperty("relationshipType").GetString());
        Assert.Equal("challenged", relationship.GetProperty("status").GetString());
        Assert.Equal(records.Parent, relationship.GetProperty("parent").GetProperty("personId").GetGuid());
        Assert.Equal(records.Child, relationship.GetProperty("child").GetProperty("personId").GetGuid());

        JsonElement source = Only(memo, "sources");
        Assert.Equal(records.Source, source.GetProperty("sourceId").GetGuid());
        Assert.Equal("Baptism register", source.GetProperty("untrusted").GetProperty("title").GetString());

        JsonElement repository = Only(memo, "repositories");
        Assert.Equal(records.Repository, repository.GetProperty("repositoryId").GetGuid());
        Assert.Equal("Parish archive", repository.GetProperty("untrusted").GetProperty("name").GetString());

        Assert.Equal([(1, records.FirstCitation), (2, records.SecondCitation)], Citations(memo));
        JsonElement citation = memo.GetProperty("citations")[0];
        Assert.Equal(records.Source, citation.GetProperty("sourceId").GetGuid());
        Assert.Equal("1875", citation.GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal("no. 1", citation.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("Baptism register", citation.GetProperty("untrusted").GetProperty("sourceTitle").GetString());
        Assert.Equal(3, memo.GetProperty("nextCitationNumber").GetInt32());

        JsonElement linked = Only(memo, "memos");
        Assert.Equal(other, linked.GetProperty("memoId").GetGuid());
        Assert.Equal("Parish search", linked.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("closed", linked.GetProperty("state").GetString());
        Assert.Equal("1891", linked.GetProperty("date").GetString());

        // The other memo shows the same link.
        JsonElement back = Only(await ReadAsync(other), "memos");
        Assert.Equal(id, back.GetProperty("memoId").GetGuid());
        Assert.Equal(linked.GetProperty("linkId").GetGuid(), back.GetProperty("linkId").GetGuid());

        Task<HttpResponseMessage> PostLinksAsync(Guid memoId, params object[] links) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/memos/{memoId}/links", new { links }, ct);

        Task<HttpResponseMessage> RemoveAsync(Guid memoId, Guid linkId) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/memos/{memoId}/links/{linkId}", null, ct);

        static async Task AssertRefusedAsync(HttpResponseMessage response, string code, HttpStatusCode status = HttpStatusCode.BadRequest)
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }

        await AssertRefusedAsync(await PostLinksAsync(id, new { personId = records.Child }), "already_linked");
        await AssertRefusedAsync(await PostLinksAsync(other, new { memoId = id }), "already_linked");
        await AssertRefusedAsync(await PostLinksAsync(id, new { personId = records.Parent, sourceId = records.Source }), "invalid_value");
        await AssertRefusedAsync(await PostLinksAsync(id, new { }), "invalid_value");
        await AssertRefusedAsync(await PostLinksAsync(id, new { memoId = id }), "invalid_value");
        await AssertRefusedAsync(await PostLinksAsync(id), "invalid_value");
        await AssertRefusedAsync(
            await PostLinksAsync(id, new { personId = Guid.NewGuid() }), "record_not_found", HttpStatusCode.NotFound);
        await AssertRefusedAsync(
            await WebTestClient.SendJsonAsync(
                web,
                HttpMethod.Post,
                "/api/memos",
                new { title = "Too many", links = Enumerable.Repeat(new { personId = records.Child }, 51) },
                ct),
            "invalid_value");

        // A refused batch writes none of its links.
        await AssertRefusedAsync(await PostLinksAsync(id, new { personId = records.Parent }, new { personId = records.Child }), "already_linked");
        Assert.Single((await ReadAsync(id)).GetProperty("people").EnumerateArray());

        Guid LinkOf(JsonElement read, Guid citationId) =>
            read.GetProperty("citations").EnumerateArray()
                .Single(c => c.GetProperty("citationId").GetGuid() == citationId)
                .GetProperty("linkId").GetGuid();

        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(id, LinkOf(memo, records.SecondCitation))).StatusCode);
        HttpResponseMessage added = await PostLinksAsync(id, new { citationId = records.ThirdCitation });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid thirdLink = Assert.Single((await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("ids").EnumerateArray()).GetGuid();
        memo = await ReadAsync(id);
        Assert.Equal([(1, records.FirstCitation), (3, records.ThirdCitation)], Citations(memo));
        Assert.Equal(thirdLink, LinkOf(memo, records.ThirdCitation));

        Assert.Equal(HttpStatusCode.OK, (await PostLinksAsync(id, new { citationId = records.SecondCitation })).StatusCode);
        memo = await ReadAsync(id);
        Assert.Equal([(1, records.FirstCitation), (3, records.ThirdCitation), (4, records.SecondCitation)], Citations(memo));
        Assert.Equal(5, memo.GetProperty("nextCitationNumber").GetInt32());

        // The link between two memos is removed from either of them.
        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(other, linked.GetProperty("linkId").GetGuid())).StatusCode);
        Assert.Empty((await ReadAsync(id)).GetProperty("memos").EnumerateArray());
        Assert.Empty((await ReadAsync(other)).GetProperty("memos").EnumerateArray());

        Guid third = await WebTestClient.CreateAsync(
            web, "/api/memos", new { title = "Another", links = new[] { new { personId = records.Parent } } }, ct);
        Guid unrelated = Only(await ReadAsync(third), "people").GetProperty("linkId").GetGuid();
        await AssertRefusedAsync(await RemoveAsync(id, unrelated), "record_not_found", HttpStatusCode.NotFound);
        Assert.Single((await ReadAsync(third)).GetProperty("people").EnumerateArray());
    }

    [Fact]
    public async Task Deleting_a_linked_record_drops_its_link_and_keeps_the_memo()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        Records records = await SeedAsync(factory, editor, ct);

        Guid emptySource = Guid.Empty;
        Guid usedRepository = Guid.Empty;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                new Actor(editor.Id, editor.UserName!, "test"),
                async (writes, token) =>
                {
                    emptySource = await writes.CreateSourceAsync(new("Unread register"), token);
                    usedRepository = await writes.CreateRepositoryAsync("Town hall", null, null, token);
                    await writes.CreateHoldingAsync(records.Source, usedRepository, null, null, token);
                },
                ct);
        }

        Guid other = await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Parish search" }, ct);
        Guid id = await WebTestClient.CreateAsync(
            web,
            "/api/memos",
            new
            {
                title = "Who were the parents?",
                text = "Not yet known.",
                links = new object[]
                {
                    new { personId = records.Child },
                    new { factId = records.Fact },
                    new { relationshipId = records.Relationship },
                    new { citationId = records.FirstCitation },
                    new { sourceId = emptySource },
                    new { repositoryId = records.Repository },
                    new { repositoryId = usedRepository },
                    new { memoId = other },
                },
            },
            ct);

        // A link another memo holds to this one.
        await WebTestClient.CreateAsync(web, "/api/memos", new { title = "Follow-up", links = new[] { new { memoId = id } } }, ct);

        async Task<int[]> CountsAsync()
        {
            JsonElement memo = await WebTestClient.GetOkAsync(web, $"/api/memos/{id}", ct);
            Assert.Equal("Not yet known.", memo.GetProperty("untrusted").GetProperty("text").GetString());
            return new[] { "people", "facts", "relationships", "citations", "sources", "repositories", "memos" }
                .Select(links => memo.GetProperty(links).GetArrayLength())
                .ToArray();
        }

        // The stored links, which a read that leaves out deleted records would not show.
        async Task<int> LiveLinksAsync()
        {
            await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().MemoLinks
                .CountAsync(l => l.MemoId == id || l.LinkedMemoId == id, ct);
        }

        Task<HttpResponseMessage> DeleteAsync(string url) => WebTestClient.SendJsonAsync(web, HttpMethod.Delete, url, null, ct);

        async Task DeletedAsync(string url, int liveLinks, int[] counts)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync(url)).StatusCode);
            Assert.Equal(liveLinks, await LiveLinksAsync());
            Assert.Equal(counts, await CountsAsync());
        }

        Assert.Equal(new[] { 1, 1, 1, 1, 1, 2, 2 }, await CountsAsync());
        Assert.Equal(9, await LiveLinksAsync());

        HttpResponseMessage refused = await DeleteAsync($"/api/repositories/{usedRepository}");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("record_in_use", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(9, await LiveLinksAsync());

        await DeletedAsync($"/api/persons/{records.Child}", 6, [0, 0, 0, 1, 1, 2, 2]);
        await DeletedAsync($"/api/citations/{records.FirstCitation}", 5, [0, 0, 0, 0, 1, 2, 2]);
        await DeletedAsync($"/api/sources/{emptySource}", 4, [0, 0, 0, 0, 0, 2, 2]);
        await DeletedAsync($"/api/repositories/{records.Repository}", 3, [0, 0, 0, 0, 0, 1, 2]);
        await DeletedAsync($"/api/memos/{other}", 2, [0, 0, 0, 0, 0, 1, 1]);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAsync($"/api/memos/{id}")).StatusCode);
        Assert.Equal(0, await LiveLinksAsync());
        await WebTestClient.GetOkAsync(web, $"/api/repositories/{usedRepository}", ct);
    }

    // One record of each kind a memo links to, besides memos: a parent and a child, the child's occupation, the relationship
    // between them, a source with three citations and a repository.
    private sealed record Records(
        Guid Parent, Guid Child, Guid Fact, Guid Relationship, Guid Source, Guid Repository, Guid FirstCitation, Guid SecondCitation, Guid ThirdCitation);

    private static async Task<Records> SeedAsync(KapwaApiFactory factory, User editor, CancellationToken ct)
    {
        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        IServiceProvider services = scope.ServiceProvider;
        Actor actor = new(editor.Id, editor.UserName!, "test");
        TestCreates creates = new(services);
        Guid parent = (await creates.PersonAsync(actor, new NewPerson("Jose Cruz", "male"), ct)).PersonId;
        Guid child = (await creates.PersonAsync(actor, new NewPerson("Ana Cruz", "female"), ct)).PersonId;
        Guid fact = (await creates.FactAsync(
            actor, new NewFact("occupation", [new NewFactParticipant(child, "subject")], Value: "Weaver", Date: "1891"), ct)).FactId;
        Guid relationship = (await creates.RelationshipAsync(actor, new NewRelationship(parent, child, Status: "challenged"), ct)).RelationshipId;
        Guid source = Guid.Empty;
        Guid repository = Guid.Empty;
        List<Guid> citations = [];
        await TestWrites.RunAsync(
            services,
            actor,
            async (writes, token) =>
            {
                repository = await writes.CreateRepositoryAsync("Parish archive", null, null, token);
                source = await writes.CreateSourceAsync(new("Baptism register"), token);
                foreach (string locator in new[] { "no. 1", "no. 2", "no. 3" })
                {
                    citations.Add(await writes.CreateCitationAsync(source, new CitationValues(locator, null, "1875", null), token));
                }
            },
            ct);
        return new Records(parent, child, fact, relationship, source, repository, citations[0], citations[1], citations[2]);
    }
}
