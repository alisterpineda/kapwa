using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Rest;

public class CitationSaveTests(PostgresFixture postgres)
{
    private static object NewCitation(Guid father, string locator, string date = "1917-10-14") => new
    {
        source = new { title = "Loon. Baptisms 1917", holdings = new[] { new { repositoryName = "FamilySearch" } }, notes = "Bound volume." },
        citation = new { locator },
        names = new object[]
        {
            new { @ref = "child", nameAsWritten = "Vicente", notes = "the baptised", person = new { nameAsWritten = "Vicente Pantillana", sex = "male" } },
            new { @ref = "father", nameAsWritten = "Antonio", personId = father },
            new { @ref = "mother", nameAsWritten = "Josefa", person = new { nameAsWritten = "Josefa Cruz", sex = "female" } },
            new { @ref = "witness", nameAsWritten = "Pedro" },
        },
        facts = new object[]
        {
            new
            {
                type = "baptism",
                participants = new[] { new { name = "child", role = "child" } },
                date,
            },
            new { type = "residence", participants = new[] { new { name = "father", role = "subject" } } },
        },
        relationships = new object[]
        {
            new { kind = "parent_child", from = "father", to = "child", relationshipType = "step" },
            new { kind = "parent_child", from = "mother", to = "child" },
        },
    };

    [Fact]
    public async Task A_browser_save_that_sends_no_notes_for_a_new_fact_stores_none()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", NewCitation(father, "f. 84, no. 461"), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<CitationLink> links = await db.CitationLinks.Where(l => l.CitationId == citationId).ToListAsync(ct);
        List<Guid> factIds = [.. links.Select(l => l.FactId).OfType<Guid>()];
        List<Guid> relationshipIds = [.. links.Select(l => l.RelationshipId).OfType<Guid>()];
        List<Fact> facts = await db.Facts.Where(f => factIds.Contains(f.Id)).ToListAsync(ct);
        List<Relationship> relationships = await db.Relationships.Where(r => relationshipIds.Contains(r.Id)).ToListAsync(ct);
        Assert.Equal(2, facts.Count);
        Assert.All(facts, f => Assert.Null(f.Notes));
        Assert.Equal(2, relationships.Count);
        Assert.All(relationships, r => Assert.Null(r.Status));
        Assert.All(relationships, r => Assert.Null(r.Notes));
    }

    [Fact]
    public async Task A_new_citation_is_saved_whole_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", NewCitation(father, "f. 84, no. 461"), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement body = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = body.GetProperty("citationId").GetGuid();
        Guid sourceId = body.GetProperty("sourceId").GetGuid();

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Null(read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(sourceId, read.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("FamilySearch", read.GetProperty("source").GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal("Bound volume.", read.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("f. 84, no. 461", read.GetProperty("untrusted").GetProperty("locator").GetString());

        JsonElement[] names = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).ToArray();
        Assert.Equal(["Vicente", "Antonio", "Josefa", "Pedro"], names.Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal("the baptised", names[0].GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(father, names[1].GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal(JsonValueKind.Null, names[3].GetProperty("person").ValueKind);
        Guid childId = names[0].GetProperty("person").GetProperty("personId").GetGuid();
        Guid motherId = names[2].GetProperty("person").GetProperty("personId").GetGuid();

        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        JsonElement[] facts = cites.Where(c => c.GetProperty("targetType").GetString() == "fact").ToArray();
        JsonElement[] relationships = cites.Where(c => c.GetProperty("targetType").GetString() != "fact").ToArray();
        Assert.Equal(2, facts.Length);
        Assert.Equal(2, relationships.Length);
        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("factOrRelationshipType").GetString() == "baptism");
        Assert.Equal("1917-10-14", baptism.GetProperty("fact").GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(childId, Assert.Single(baptism.GetProperty("fact").GetProperty("participants").EnumerateArray()).GetProperty("personId").GetGuid());
        Assert.Single(facts, f => f.GetProperty("factOrRelationshipType").GetString() == "residence");

        JsonElement fatherPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement fatherLink = Assert.Single(fatherPerson.GetProperty("relationships").EnumerateArray());
        Assert.Equal("step", fatherLink.GetProperty("relationshipType").GetString());
        Assert.Equal(childId, fatherLink.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        JsonElement motherPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{motherId}", ct);
        Assert.Equal("birth", Assert.Single(motherPerson.GetProperty("relationships").EnumerateArray()).GetProperty("relationshipType").GetString());

        JsonElement child = await WebTestClient.GetOkAsync(web, $"/api/persons/{childId}", ct);
        Assert.Equal("male", child.GetProperty("sex").GetString());
        Assert.Equal("Vicente Pantillana", Assert.Single(child.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty(child.GetProperty("names")[0].GetProperty("parts").EnumerateArray());

        using IServiceScope scope = factory.Services.CreateScope();
        List<AuditEntry> rows = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries
            .Where(a => a.RecordId == citationId || a.RecordId == childId).ToListAsync(ct);
        Guid batchId = rows.Select(r => r.BatchId).Distinct().Single();
        List<AuditEntry> inBatch = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
        Assert.All(inBatch, r => Assert.Equal("web", r.ClientId));
        Assert.True(inBatch.Count > 10);
        Assert.Equal(inBatch.Count, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.CountAsync(a => a.ClientId == "web", ct));
    }

    [Fact]
    public async Task A_relationship_the_tree_already_holds_is_cited_not_made_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Pantillana", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Pantillana", ct);
        await McpTestClient.CallOkAsync(client, "create_relationship", $$$"""
            {"parentPersonId": "{{{father}}}", "childPersonId": "{{{child}}}", "relationshipType": "adopted"}
            """, ct);

        object Body(string locator, params object[] relationships) => new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { locator },
            names = new object[]
            {
                new { @ref = "father", nameAsWritten = "Antonio", personId = father },
                new { @ref = "child", nameAsWritten = "Vicente", personId = child },
            },
            relationships,
        };

        object Line() => new { kind = "parent_child", from = "father", to = "child", relationshipType = "birth" };

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", Body("no. 1", Line()), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.Equal("adopted", relationship.GetProperty("relationshipType").GetString());
        JsonElement citation = Assert.Single(relationship.GetProperty("citations").EnumerateArray());
        Assert.Equal(citationId, citation.GetProperty("citationId").GetGuid());
        JsonElement cite = Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("cites").EnumerateArray());
        Assert.Equal("adopted", cite.GetProperty("relationship").GetProperty("relationshipType").GetString());

        // A citation states a relationship once: two lines for one pair are refused and write nothing.
        HttpResponseMessage twice = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", Body("no. 2", Line(), Line()), ct);
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("already_cited", (await twice.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement same = Assert.Single(after.GetProperty("relationships").EnumerateArray());
        Assert.Equal(1, same.GetProperty("citations").GetArrayLength());

        // So are two lines for a pair the tree does not hold.
        Guid other = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        HttpResponseMessage fresh = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { locator = "no. 3" },
            names = new object[]
            {
                new { @ref = "mother", nameAsWritten = "Josefa", personId = other },
                new { @ref = "child", nameAsWritten = "Vicente", personId = child },
            },
            relationships = new object[]
            {
                new { kind = "parent_child", from = "mother", to = "child" },
                new { kind = "parent_child", from = "mother", to = "child" },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, fresh.StatusCode);
        JsonElement mother = await WebTestClient.GetOkAsync(web, $"/api/persons/{other}", ct);
        Assert.Empty(mother.GetProperty("relationships").EnumerateArray());
    }

    [Fact]
    public async Task A_relationship_given_by_its_id_is_the_one_cited()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Pantillana", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Pantillana", ct);

        async Task<Guid> RelateAsync(string type) => (await McpTestClient.CallOkAsync(client, "create_relationship", $$$"""
            {"parentPersonId": "{{{father}}}", "childPersonId": "{{{child}}}", "relationshipType": "{{{type}}}"}
            """, ct)).GetProperty("relationshipId").GetGuid();

        Guid first = await RelateAsync("adopted");
        Guid second = await RelateAsync("birth");

        object[] names =
        [
            new { @ref = "father", nameAsWritten = "Antonio", personId = father },
            new { @ref = "child", nameAsWritten = "Vicente", personId = child },
        ];

        Task<HttpResponseMessage> PostAsync(string locator, params object[] relationships) => WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { locator },
            names,
            relationships,
        }, ct);

        async Task<Guid[]> CitedAsync(Guid citationId) =>
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("cites").EnumerateArray()
                .Select(c => c.GetProperty("targetId").GetGuid())
                .ToArray();

        // A new citation.
        HttpResponseMessage saved = await PostAsync("no. 1", new { relationshipId = second });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        Assert.Equal([second], await CitedAsync(citationId));

        // An existing one.
        HttpResponseMessage empty = await PostAsync("no. 2");
        Guid existing = (await empty.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        HttpResponseMessage put = await PutAsync(web, existing, new { citation = Locators("no. 2"), relationships = new[] { new { relationshipId = second } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        Assert.Equal([second], await CitedAsync(existing));
        Assert.Equal(2, await CountAsync(factory, db => db.Relationships, ct));

        // A relationship is cited once.
        HttpResponseMessage again = await PutAsync(web, existing, new { citation = Locators("no. 2"), relationships = new[] { new { relationshipId = second } } }, ct);
        Assert.Equal("already_cited", await CodeAsync(again, ct));

        // The other of the pair is another relationship.
        HttpResponseMessage both = await PostAsync("no. 3", new { relationshipId = first }, new { relationshipId = second });
        Assert.Equal(HttpStatusCode.OK, both.StatusCode);
        Guid bothId = (await both.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        Assert.Equal(new[] { first, second }.Order(), (await CitedAsync(bothId)).Order());

        foreach (object line in new object[] { new { relationshipId = second, from = "father" }, new { relationshipId = second, to = "child" } })
        {
            HttpResponseMessage mixed = await PostAsync("no. 4", line);
            Assert.Equal(HttpStatusCode.BadRequest, mixed.StatusCode);
            Assert.Equal("invalid_value", await CodeAsync(mixed, ct));
        }

        HttpResponseMessage unknown = await PostAsync("no. 5", new { relationshipId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", await CodeAsync(unknown, ct));
        Assert.Equal(3, await CountAsync(factory, db => db.Citations, ct));
        Assert.Equal(2, await CountAsync(factory, db => db.Relationships, ct));
    }

    [Fact]
    public async Task A_relationship_the_save_removes_cannot_be_cited_by_its_id()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        Guid relationshipId = Assert.Single(person.GetProperty("relationships").EnumerateArray()).GetProperty("id").GetGuid();

        HttpResponseMessage refused = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("1"),
            relationships = new[] { new { relationshipId } },
            remove = new { citationLinkIdsWithFactOrRelationship = new[] { citation.RelationshipLink } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", await CodeAsync(refused, ct));
        Assert.Equal(1, await CountAsync(factory, db => db.Relationships, ct));
    }

    [Fact]
    public async Task A_citation_s_record_date_is_its_own_or_else_its_source_s()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        Guid sourceId = await WebTestClient.CreateAsync(web, "/api/sources", new { title = "Loon. Censuses", date = "bet 1915-12-01 and 1918-10-31" }, ct);

        async Task<Guid> SaveAsync(object citation)
        {
            HttpResponseMessage saved = await WebTestClient.SendJsonAsync(
                web,
                HttpMethod.Post,
                "/api/citations",
                new
                {
                    sourceId,
                    citation,
                    names = new object[] { new { @ref = "father", nameAsWritten = "Antonio", personId = father } },
                    facts = new object[] { new { type = "residence", participants = new[] { new { name = "father", role = "subject" } } } },
                },
                ct);
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            return (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        }

        Guid a = await SaveAsync(new { locator = "no. 1", date = "1917-10-14" });
        JsonElement readA = await WebTestClient.GetOkAsync(web, $"/api/citations/{a}", ct);
        Assert.Equal("1917-10-14", readA.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("1917-10-14", readA.GetProperty("recordDate").GetProperty("normalized").GetString());
        Assert.Equal("between", readA.GetProperty("source").GetProperty("date").GetProperty("qualifier").GetString());

        Guid b = await SaveAsync(new { locator = "no. 2" });
        JsonElement readB = await WebTestClient.GetOkAsync(web, $"/api/citations/{b}", ct);
        Assert.Equal(JsonValueKind.Null, readB.GetProperty("date").ValueKind);
        AssertSourceSpan(readB.GetProperty("recordDate"));

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement factB = person.GetProperty("facts").EnumerateArray().First(f => f.GetProperty("citations").EnumerateArray().Any(c => c.GetProperty("citationId").GetGuid() == b));
        AssertSourceSpan(factB.GetProperty("citations")[0].GetProperty("recordDate"));
        JsonElement namedInB = person.GetProperty("namedIn").EnumerateArray().First(n => n.GetProperty("citationId").GetGuid() == b);
        AssertSourceSpan(namedInB.GetProperty("recordDate"));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, b, new { citation = new { locator = "no. 2", date = "1916-05-02" } }, ct)).StatusCode);
        JsonElement dated = await WebTestClient.GetOkAsync(web, $"/api/citations/{b}", ct);
        Assert.Equal("1916-05-02", dated.GetProperty("recordDate").GetProperty("normalized").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, b, new { citation = new { locator = "no. 2" } }, ct)).StatusCode);
        AssertSourceSpan((await WebTestClient.GetOkAsync(web, $"/api/citations/{b}", ct)).GetProperty("recordDate"));

        Assert.Equal(HttpStatusCode.NoContent, (await PutAsync(web, b, new { citation = new { locator = "no. 2", date = "1916-05-02" } }, ct)).StatusCode);
        HttpResponseMessage refused = await PutAsync(web, b, new { citation = new { locator = "no. 2", date = "31 Feb 1900" } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_date", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal("1916-05-02", (await WebTestClient.GetOkAsync(web, $"/api/citations/{b}", ct)).GetProperty("date").GetProperty("normalized").GetString());

        static void AssertSourceSpan(JsonElement recordDate)
        {
            Assert.Equal("1915-12-01", recordDate.GetProperty("sortDate").GetString());
            Assert.Equal("1918-10-31", recordDate.GetProperty("sortDateEnd").GetString());
        }
    }

    [Fact]
    public async Task A_rejected_part_leaves_nothing_written()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        HttpResponseMessage rejected = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", NewCitation(father, "f. 84, no. 461", date: "31 Feb 1900"), ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("invalid_date", (await rejected.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        foreach ((string kind, string query) in new[] { ("source", "Baptisms"), ("person", "Vicente"), ("person", "Josefa") })
        {
            JsonElement found = await WebTestClient.GetOkAsync(web, $"/api/search?kind={kind}&q={query}", ct);
            Assert.Empty(found.GetProperty("results").EnumerateArray());
        }

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Assert.Equal(0, await db.Citations.CountAsync(ct));
        Assert.Equal(0, await db.Repositories.CountAsync(ct));
        Assert.Equal(1, await db.Persons.CountAsync(ct));
    }

    private sealed record StoredCitation(Guid CitationId, Guid[] NameIds, Guid BirthLink, Guid BirthId, Guid RelationshipLink);

    // A citation with names A (linked to the first person), B (a name only) and C (linked to the second), a birth of A and a parent-child relationship from C to A.
    private static async Task<StoredCitation> PostBaseCitationAsync(HttpClient web, Guid first, Guid second, string locator, CancellationToken ct)
    {
        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms " + locator },
            citation = new { locator },
            names = new object[]
            {
                new { @ref = "a", nameAsWritten = "Vicente", personId = first },
                new { @ref = "b", nameAsWritten = "Pedro" },
                new { @ref = "c", nameAsWritten = "Josefa", personId = second },
            },
            facts = new object[]
            {
                new { type = "birth", participants = new[] { new { name = "a", role = "child" } }, date = "1890" },
            },
            relationships = new object[] { new { kind = "parent_child", from = "c", to = "a" } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        return await ReadStoredAsync(web, citationId, ct);
    }

    private static async Task<StoredCitation> ReadStoredAsync(HttpClient web, Guid citationId, CancellationToken ct)
    {
        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid[] nameIds = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).Select(n => n.GetProperty("id").GetGuid()).ToArray();
        JsonElement birth = read.GetProperty("cites").EnumerateArray().First(c => c.GetProperty("factOrRelationshipType").GetString() == "birth");
        JsonElement relationship = read.GetProperty("cites").EnumerateArray().First(c => c.GetProperty("targetType").GetString() != "fact");
        return new StoredCitation(citationId, nameIds, birth.GetProperty("citationLinkId").GetGuid(), birth.GetProperty("targetId").GetGuid(), relationship.GetProperty("citationLinkId").GetGuid());
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient web, Guid citationId, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/citations/{citationId}", body, ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response, CancellationToken ct) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();

    private static object Locators(string locator) => new { locator };

    [Fact]
    public async Task A_save_that_changes_a_stored_fact_keeps_its_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/facts/{citation.BirthId}", new
        {
            value = (string?)null,
            date = "1890",
            notes = "The register is clear on the year.",
        }, ct)).StatusCode);

        HttpResponseMessage put = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("1"),
            names = new object[]
            {
                new { @ref = "a", id = citation.NameIds[0], nameAsWritten = "Vicente", personId = first },
            },
            facts = new object[]
            {
                new { citationLinkId = citation.BirthLink, value = (string?)null, date = "abt 1891" },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement birth = (await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct)).GetProperty("facts").EnumerateArray()
            .Single(f => f.GetProperty("id").GetGuid() == citation.BirthId);
        Assert.Equal("abt 1891", birth.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("The register is clear on the year.", birth.GetProperty("untrusted").GetProperty("notes").GetString());
    }

    [Fact]
    public async Task A_citation_saved_in_the_browser_states_a_military_service()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Guerrilla roster" },
            citation = new { locator = "p. 3" },
            names = new object[] { new { @ref = "a", nameAsWritten = "Vicente", personId = person } },
            facts = new object[]
            {
                new
                {
                    type = "military_service",
                    participants = new[] { new { name = "a", role = "subject" } },
                    militaryForce = "Luzon Guerrilla Army Forces",
                    unit = "Squadron 203",
                    rank = "Private",
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        async Task<(JsonElement Line, Guid NameId)> ReadAsync()
        {
            JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
            return (Assert.Single(read.GetProperty("cites").EnumerateArray()), Assert.Single(read.GetProperty("names").EnumerateArray()).GetProperty("id").GetGuid());
        }

        static void AssertService(JsonElement line, string rank)
        {
            JsonElement untrusted = line.GetProperty("fact").GetProperty("untrusted");
            Assert.Equal("Luzon Guerrilla Army Forces", untrusted.GetProperty("militaryForce").GetString());
            Assert.Equal("Squadron 203", untrusted.GetProperty("unit").GetString());
            Assert.Equal(rank, untrusted.GetProperty("rank").GetString());
        }

        (JsonElement line, Guid nameId) = await ReadAsync();
        AssertService(line, "Private");

        HttpResponseMessage put = await PutAsync(web, citationId, new
        {
            citation = Locators("p. 3"),
            names = new object[] { new { @ref = "a", id = nameId, nameAsWritten = "Vicente", personId = person } },
            facts = new object[]
            {
                new
                {
                    citationLinkId = line.GetProperty("citationLinkId").GetGuid(),
                    militaryForce = "Luzon Guerrilla Army Forces",
                    unit = "Squadron 203",
                    rank = "Corporal",
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        AssertService((await ReadAsync()).Line, "Corporal");
    }

    [Fact]
    public async Task A_save_that_changes_the_citation_writes_its_place_in_the_source_and_notes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "f. 84, no. 1", ct);

        HttpResponseMessage put = await PutAsync(web, citation.CitationId, new { citation = new { notes = "Checked again.", locator = "f. 84, no. 2" } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Citation saved = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Citations.SingleAsync(c => c.Id == citation.CitationId, ct);
            Assert.Equal("Checked again.", saved.Notes);
            Assert.Equal("f. 84, no. 2", saved.Locator);
        }
    }

    [Fact]
    public async Task One_request_edits_adds_and_removes_and_leaves_the_rest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);

        HttpResponseMessage put = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("1"),
            names = new object[]
            {
                new { @ref = "a", id = citation.NameIds[0], nameAsWritten = "Vicente Alagon y Cruz", personId = first },
                new { @ref = "b", id = citation.NameIds[1], nameAsWritten = "Pedro", person = new { nameAsWritten = "Pedro" } },
            },
            facts = new object[]
            {
                new { citationLinkId = citation.BirthLink, value = (string?)null, date = "abt 1890" },
                new { type = "residence", participants = new[] { new { name = "b", role = "subject" } } },
            },
            remove = new { nameIds = new[] { citation.NameIds[2] } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct);
        JsonElement[] names = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).ToArray();
        Assert.Equal(["Vicente Alagon y Cruz", "Pedro"], names.Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal(first, names[0].GetProperty("person").GetProperty("personId").GetGuid());
        Guid pedro = names[1].GetProperty("person").GetProperty("personId").GetGuid();
        JsonElement pedroPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{pedro}", ct);
        Assert.Equal("Pedro", Assert.Single(pedroPerson.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        Assert.Equal(3, cites.Length);
        JsonElement birth = Assert.Single(cites, c => c.GetProperty("factOrRelationshipType").GetString() == "birth");
        Assert.Equal("abt 1890", birth.GetProperty("fact").GetProperty("date").GetProperty("normalized").GetString());
        Assert.Single(cites, c => c.GetProperty("factOrRelationshipType").GetString() == "residence");
        JsonElement relationship = Assert.Single(cites, c => c.GetProperty("targetType").GetString() != "fact");
        Assert.Equal(citation.RelationshipLink, relationship.GetProperty("citationLinkId").GetGuid());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> web2 = await db.AuditEntries.Where(a => a.ClientId == "web" && a.RecordId == citation.NameIds[1]).ToListAsync(ct);
        Assert.Equal(2, web2.Select(a => a.BatchId).Distinct().Count());
        Guid putBatch = web2.OrderBy(a => a.Id).Last().BatchId;
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == citation.BirthId, ct) > 0);
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == citation.NameIds[2], ct) > 0);
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == citation.NameIds[0], ct) > 0);

        // A request that changes nothing writes nothing.
        int before = await db.AuditEntries.CountAsync(ct);
        HttpResponseMessage same = await PutAsync(web, citation.CitationId, new { citation = Locators("1") }, ct);
        Assert.Equal(HttpStatusCode.NoContent, same.StatusCode);
        Assert.Equal(before, await db.AuditEntries.CountAsync(ct));

        // An ID that no longer exists is refused.
        HttpResponseMessage gone = await PutAsync(web, citation.CitationId, new { citation = Locators("1"), remove = new { nameIds = new[] { citation.NameIds[2] } } }, ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_removed_citation_link_keeps_or_takes_its_fact_or_relationship_as_asked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);

        HttpResponseMessage kept = await PutAsync(web, citation.CitationId, new { citation = Locators("1"), remove = new { citationLinkIds = new[] { citation.RelationshipLink } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.True(relationship.GetProperty("unsourced").GetBoolean());
        Assert.Equal(0, relationship.GetProperty("citations").GetArrayLength());
        Assert.DoesNotContain(
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct)).GetProperty("cites").EnumerateArray(),
            c => c.GetProperty("targetType").GetString() != "fact");

        Guid third = await McpTestClient.CreatePersonAsync(client, "Pedro Reyes", ct);
        Guid fourth = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        StoredCitation other = await PostBaseCitationAsync(web, third, fourth, "2", ct);
        HttpResponseMessage taken = await PutAsync(web, other.CitationId, new { citation = Locators("2"), remove = new { citationLinkIdsWithFactOrRelationship = new[] { other.BirthLink } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, taken.StatusCode);
        JsonElement thirdPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{third}", ct);
        Assert.DoesNotContain(thirdPerson.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{other.CitationId}", ct)).GetProperty("cites").EnumerateArray());

        // The first person's birth was never removed.
        Assert.Contains(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
    }

    [Fact]
    public async Task A_fact_another_citation_cites_is_not_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);

        HttpResponseMessage citing = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Burials" },
            citation = Locators("9"),
            names = new object[] { new { @ref = "a", nameAsWritten = "Vicente", personId = first } },
            facts = new object[] { new { factId = citation.BirthId } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, citing.StatusCode);

        HttpResponseMessage refused = await PutAsync(web, citation.CitationId, new { citation = Locators("1"), remove = new { citationLinkIdsWithFactOrRelationship = new[] { citation.BirthLink } } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("cited_elsewhere", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        JsonElement birth = Assert.Single(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        Assert.Equal(2, birth.GetProperty("citations").GetArrayLength());
    }

    [Fact]
    public async Task A_fact_the_citation_already_cites_is_refused_unless_its_line_is_removed_in_the_same_save()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "1", ct);

        async Task<Guid[]> BirthLinksAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct)).GetProperty("cites").EnumerateArray()
                .Where(c => c.GetProperty("targetId").GetGuid() == citation.BirthId)
                .Select(c => c.GetProperty("citationLinkId").GetGuid())
                .ToArray();

        HttpResponseMessage again = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("1"),
            facts = new object[] { new { factId = citation.BirthId } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("already_cited", (await again.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal([citation.BirthLink], await BirthLinksAsync());

        HttpResponseMessage moved = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("1"),
            facts = new object[] { new { factId = citation.BirthId } },
            remove = new { citationLinkIds = new[] { citation.BirthLink } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);
        Guid newLink = Assert.Single(await BirthLinksAsync());
        Assert.NotEqual(citation.BirthLink, newLink);
    }

    [Fact]
    public async Task A_new_source_saved_with_a_citation_gets_its_holdings_and_reuses_a_repository_by_name()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SaveAsync(object holdings, string locator) => WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = $"Register {locator}", holdings },
            citation = new { locator },
        }, ct);
        async Task<JsonElement> HoldingsAsync(HttpResponseMessage saved)
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
            Guid sourceId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("sourceId").GetGuid();
            return (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("holdings");
        }

        JsonElement first = await HoldingsAsync(await SaveAsync(
            new object[] { new { repositoryName = "FamilySearch", note = "film 007768837" }, new { repositoryName = "Maribojoc parish" } }, "1"));
        Assert.Equal(2, first.GetArrayLength());
        Assert.Equal("FamilySearch", first[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal("film 007768837", first[0].GetProperty("untrusted").GetProperty("note").GetString());
        Assert.Equal("Maribojoc parish", first[1].GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal(JsonValueKind.Null, first[1].GetProperty("untrusted").GetProperty("note").ValueKind);

        JsonElement second = await HoldingsAsync(await SaveAsync(new object[] { new { repositoryName = "FamilySearch" } }, "2"));
        Assert.Equal(first[0].GetProperty("repositoryId").GetGuid(), second[0].GetProperty("repositoryId").GetGuid());
        Assert.Equal(2, await CountAsync(factory, db => db.Repositories, ct));

        int sources = await CountAsync(factory, db => db.Sources, ct);
        HttpResponseMessage twice = await SaveAsync(new object[] { new { repositoryName = "FamilySearch" }, new { repositoryName = "FamilySearch" } }, "3");
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Equal("invalid_value", (await twice.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage blank = await SaveAsync(new object[] { new { repositoryName = " " } }, "4");
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal("invalid_text", (await blank.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(sources, await CountAsync(factory, db => db.Sources, ct));
    }

    [Fact]
    public async Task A_new_source_saved_with_a_citation_keeps_its_holding_s_url()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register 9", holdings = new[] { new { repositoryName = "FamilySearch", url = "https://example.org/catalog/9" } } },
            citation = new { locator = "no. 9" },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        JsonElement citation = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(
            "https://example.org/catalog/9",
            citation.GetProperty("source").GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("url").GetString());
    }

    [Fact]
    public async Task A_citation_saved_whole_creates_updates_and_removes_its_copies_and_a_removed_copy_takes_its_images()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        // A stored repository, held by another source.
        Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register Archive", holdings = new[] { new { repositoryName = "Archive A" } } },
            citation = new { locator = "no. 1" },
        }, ct)).StatusCode);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register Copies" },
            citation = new
            {
                locator = "f. 84, no. 461",
                repositories = new object[]
                {
                    new { repositoryName = "Archive A", locator = "image 1", url = "https://archive.example/1" },
                    new { repositoryName = "Parish B", locator = "page 9" },
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement body = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = body.GetProperty("citationId").GetGuid();
        Guid sourceId = body.GetProperty("sourceId").GetGuid();

        JsonElement created = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement[] copies = created.GetProperty("repositories").EnumerateArray().ToArray();
        Assert.Equal(["Archive A", "Parish B"], copies.Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()));
        Assert.Equal("image 1", copies[0].GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("https://archive.example/1", copies[0].GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal(JsonValueKind.Null, copies[1].GetProperty("untrusted").GetProperty("url").ValueKind);
        Assert.Equal(2, (await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceId}", ct)).GetProperty("holdings").GetArrayLength());
        Assert.Equal(2, await CountAsync(factory, db => db.Repositories, ct));
        Guid archiveCopy = copies[0].GetProperty("id").GetGuid();
        Guid archiveRepository = copies[0].GetProperty("repositoryId").GetGuid();
        Guid parishCopy = copies[1].GetProperty("id").GetGuid();
        Guid parishRepository = copies[1].GetProperty("repositoryId").GetGuid();

        HttpResponseMessage upload = await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={parishCopy}", TestImages.Png(), "image/png", true, ct);
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Guid imageId = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media")[0].GetProperty("mediaId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{imageId}", ct)).StatusCode);

        // A copy that is not the citation's, a changed repository on a stored copy, and invalid removals are refused and write nothing.
        int copyRows = await CountAsync(factory, db => db.CitationHoldings.Where(c => c.DeletedAt == null), ct);
        int mediaRows = await CountAsync(factory, db => db.CitationImages.Where(m => m.DeletedAt == null), ct);
        HttpResponseMessage stranger = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84, no. 461", repositories = new object[] { new { id = Guid.NewGuid(), repositoryId = archiveRepository } } },
        }, ct);
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        Assert.Equal("record_not_found", (await stranger.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage moved = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84, no. 461", repositories = new object[] { new { id = archiveCopy, repositoryId = parishRepository } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, moved.StatusCode);
        Assert.Equal("invalid_value", (await moved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage unknownRemoval = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84, no. 461" },
            remove = new { citationHoldingIds = new[] { Guid.NewGuid() } },
        }, ct);
        Assert.Equal(HttpStatusCode.NotFound, unknownRemoval.StatusCode);
        Assert.Equal("record_not_found", (await unknownRemoval.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage duplicateRemoval = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 84, no. 461" },
            remove = new { citationHoldingIds = new[] { parishCopy, parishCopy } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, duplicateRemoval.StatusCode);
        Assert.Equal("invalid_value", (await duplicateRemoval.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage keptAndRemoved = await PutAsync(web, citationId, new
        {
            citation = new
            {
                locator = "f. 84, no. 461",
                repositories = new object[] { new { id = archiveCopy, repositoryId = archiveRepository, locator = "image 1", url = "https://archive.example/1" } },
            },
            remove = new { citationHoldingIds = new[] { archiveCopy } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, keptAndRemoved.StatusCode);
        Assert.Equal("invalid_value", (await keptAndRemoved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(copyRows, await CountAsync(factory, db => db.CitationHoldings.Where(c => c.DeletedAt == null), ct));
        Assert.Equal(mediaRows, await CountAsync(factory, db => db.CitationImages.Where(m => m.DeletedAt == null), ct));

        // Omitting a stored copy from repositories without listing it under remove leaves it and its images untouched.
        HttpResponseMessage omitted = await PutAsync(web, citationId, new
        {
            citation = new
            {
                locator = "f. 84, no. 461",
                repositories = new object[]
                {
                    new { id = archiveCopy, repositoryId = archiveRepository, locator = "image 1", url = "https://archive.example/1" },
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, omitted.StatusCode);
        JsonElement afterOmitted = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(["Archive A", "Parish B"], afterOmitted.GetProperty("repositories").EnumerateArray().Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()));
        Assert.Single(afterOmitted.GetProperty("media").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{imageId}", ct)).StatusCode);

        // Adding a new row (no id) for a repository the citation already holds without removing it is refused rather than overwriting the omitted copy.
        HttpResponseMessage collidingNewRow = await PutAsync(web, citationId, new
        {
            citation = new
            {
                locator = "f. 84, no. 461",
                repositories = new object[]
                {
                    new { id = archiveCopy, repositoryId = archiveRepository, locator = "image 1", url = "https://archive.example/1" },
                    new { repositoryId = parishRepository, locator = "page 99", url = "https://overwrite.example/99" },
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, collidingNewRow.StatusCode);
        Assert.Equal("citation_holding_exists", (await collidingNewRow.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        JsonElement afterCollision = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal("page 9", afterCollision.GetProperty("repositories")[1].GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(JsonValueKind.Null, afterCollision.GetProperty("repositories")[1].GetProperty("untrusted").GetProperty("url").ValueKind);

        // Changes the archive copy's link, drops the parish copy with its image and adds a third copy.
        HttpResponseMessage put = await PutAsync(web, citationId, new
        {
            citation = new
            {
                locator = "f. 84, no. 461",
                repositories = new object[]
                {
                    new { id = archiveCopy, repositoryId = archiveRepository, locator = "image 1", url = "https://archive.example/changed" },
                    new { repositoryName = "Diocese C", locator = "folio 3" },
                },
            },
            remove = new { citationHoldingIds = new[] { parishCopy } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement updated = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement[] after = updated.GetProperty("repositories").EnumerateArray().ToArray();
        Assert.Equal(["Archive A", "Diocese C"], after.Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()));
        Assert.Equal(archiveCopy, after[0].GetProperty("id").GetGuid());
        Assert.Equal("https://archive.example/changed", after[0].GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal("folio 3", after[1].GetProperty("untrusted").GetProperty("locator").GetString());
        JsonElement keptImage = Assert.Single(updated.GetProperty("media").EnumerateArray());
        Assert.Equal(imageId, keptImage.GetProperty("mediaId").GetGuid());
        Assert.Equal(JsonValueKind.Null, keptImage.GetProperty("citationHoldingId").ValueKind);
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{imageId}", ct)).StatusCode);

        // A save that gives no repositories leaves the copies as they were and still writes a changed locator.
        HttpResponseMessage relocated = await PutAsync(web, citationId, new { citation = new { locator = "f. 85, no. 462" } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, relocated.StatusCode);
        JsonElement last = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal("f. 85, no. 462", last.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal(2, last.GetProperty("repositories").GetArrayLength());
        Assert.Equal("https://archive.example/changed", last.GetProperty("repositories")[0].GetProperty("untrusted").GetProperty("url").GetString());

        // Sending remove.citationHoldingIds without citation.repositories deletes the listed copy and keeps its images on the citation.
        Guid dioceseCopy = last.GetProperty("repositories")[1].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={dioceseCopy}", TestImages.Png(40), "image/png", true, ct)).StatusCode);
        Guid dioceseImageId = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray()
            .Single(m => m.GetProperty("citationHoldingId").ValueKind == JsonValueKind.String).GetProperty("mediaId").GetGuid();
        HttpResponseMessage removedWithoutList = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 85, no. 462" },
            remove = new { citationHoldingIds = new[] { dioceseCopy } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, removedWithoutList.StatusCode);
        JsonElement remaining = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(["Archive A"], remaining.GetProperty("repositories").EnumerateArray().Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()));
        Assert.Equal(2, remaining.GetProperty("media").GetArrayLength());
        Assert.All(remaining.GetProperty("media").EnumerateArray(), m => Assert.Equal(JsonValueKind.Null, m.GetProperty("citationHoldingId").ValueKind));
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{dioceseImageId}", ct)).StatusCode);
    }

    [Fact]
    public async Task A_removed_copy_leaves_its_images_on_the_citation_naming_no_copy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register Copies" },
            citation = new
            {
                locator = "f. 1",
                repositories = new object[] { new { repositoryName = "Archive A" }, new { repositoryName = "Parish B" } },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        JsonElement[] copies = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("repositories").EnumerateArray().ToArray();
        Guid archiveCopy = copies[0].GetProperty("id").GetGuid();
        Guid parishCopy = copies[1].GetProperty("id").GetGuid();

        foreach ((Guid copy, int size) in new[] { (parishCopy, 20), (parishCopy, 30), (archiveCopy, 40) })
        {
            Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={copy}", TestImages.Png(size), "image/png", true, ct)).StatusCode);
        }

        JsonElement[] before = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("media").EnumerateArray().ToArray();
        Guid[] parishImages = before.Where(m => m.GetProperty("citationHoldingId").ValueKind == JsonValueKind.String && m.GetProperty("citationHoldingId").GetGuid() == parishCopy)
            .Select(m => m.GetProperty("mediaId").GetGuid()).ToArray();
        Guid archiveImage = before.Single(m => m.GetProperty("citationHoldingId").ValueKind == JsonValueKind.String && m.GetProperty("citationHoldingId").GetGuid() == archiveCopy).GetProperty("mediaId").GetGuid();
        Assert.Equal(2, parishImages.Length);

        HttpResponseMessage removed = await PutAsync(web, citationId, new
        {
            citation = new { locator = "f. 1" },
            remove = new { citationHoldingIds = new[] { parishCopy } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);

        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(["Archive A"], after.GetProperty("repositories").EnumerateArray().Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()));
        JsonElement[] media = after.GetProperty("media").EnumerateArray().ToArray();
        Assert.Equal(3, media.Length);
        foreach (Guid id in parishImages)
        {
            Assert.Equal(JsonValueKind.Null, media.Single(m => m.GetProperty("mediaId").GetGuid() == id).GetProperty("citationHoldingId").ValueKind);
            Assert.Equal(HttpStatusCode.OK, (await web.GetAsync($"/api/media/{id}", ct)).StatusCode);
        }

        Assert.Equal(archiveCopy, media.Single(m => m.GetProperty("mediaId").GetGuid() == archiveImage).GetProperty("citationHoldingId").GetGuid());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Guid batchId = (await db.AuditEntries.SingleAsync(a => a.RecordType == "citation_holding" && a.RecordId == parishCopy && a.OperationType == AuditOperationType.Delete, ct)).BatchId;
        Assert.Equal(
            parishImages.Order(),
            (await db.AuditEntries.Where(a => a.BatchId == batchId && a.RecordType == "citation_image").ToListAsync(ct)).Select(a => a.RecordId).Order());
    }

    [Fact]
    public async Task A_citation_saved_whole_goes_under_a_new_or_an_existing_source_and_is_refused_without_its_key()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body) => WebTestClient.SendJsonAsync(web, method, url, body, ct);
        Task<JsonElement> CitationAsync(Guid id) => WebTestClient.GetOkAsync(web, $"/api/citations/{id}", ct);
        async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(ct);

        // A new source under a new repository, with locator and notes.
        HttpResponseMessage created = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Baptisms 1900–1905", holdings = new[] { new { repositoryName = "FamilySearch" } } },
            citation = new { locator = "f. 4v, no. 3", notes = "Seen at the archive." },
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement first = await BodyAsync(created);
        Guid firstId = first.GetProperty("citationId").GetGuid();
        Guid sourceId = first.GetProperty("sourceId").GetGuid();

        JsonElement read = await CitationAsync(firstId);
        Assert.Equal("f. 4v, no. 3", read.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("Seen at the archive.", read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal(sourceId, read.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("FamilySearch", read.GetProperty("source").GetProperty("holdings")[0].GetProperty("untrusted").GetProperty("repositoryName").GetString());

        // An existing source takes a second citation.
        HttpResponseMessage second = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { locator = "no. 4" },
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(sourceId, (await BodyAsync(second)).GetProperty("sourceId").GetGuid());

        // A second new source finds the repository it names.
        HttpResponseMessage marriages = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Loon. Marriages 1900–1905", holdings = new[] { new { repositoryName = "FamilySearch" } } },
            citation = new { locator = "no. 1" },
        });
        Assert.Equal(HttpStatusCode.OK, marriages.StatusCode);
        Assert.Equal(1, await CountAsync(factory, db => db.Repositories, ct));

        // A citation needs no key: the same record again, or one with no locator or copies, is a new citation.
        int before = await CountAsync(factory, db => db.Citations, ct);
        HttpResponseMessage repeated = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { locator = "f. 4v, no. 3" },
        });
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        HttpResponseMessage keyless = await SendAsync(HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { },
        });
        Assert.Equal(HttpStatusCode.OK, keyless.StatusCode);
        Assert.Equal(before + 2, await CountAsync(factory, db => db.Citations, ct));
        before += 2;

        // A source is given one way or the other.
        HttpResponseMessage neither = await SendAsync(HttpMethod.Post, "/api/citations", new { citation = new { locator = "no. 9" } });
        Assert.Equal(HttpStatusCode.BadRequest, neither.StatusCode);
        Assert.Equal("invalid_value", (await BodyAsync(neither)).GetProperty("code").GetString());
        Assert.Equal(before, await CountAsync(factory, db => db.Citations, ct));

        // The citation is changed.
        HttpResponseMessage edited = await SendAsync(HttpMethod.Put, $"/api/citations/{firstId}", new
        {
            citation = new { locator = "f. 5v, no. 3", notes = "Checked again." },
        });
        Assert.Equal(HttpStatusCode.NoContent, edited.StatusCode);
        JsonElement afterEdit = (await CitationAsync(firstId)).GetProperty("untrusted");
        Assert.Equal("f. 5v, no. 3", afterEdit.GetProperty("locator").GetString());
        Assert.Equal("Checked again.", afterEdit.GetProperty("notes").GetString());
    }

    [Fact]
    public async Task A_new_source_and_a_copy_at_the_same_new_repository_share_one_holding()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        string unique = Guid.NewGuid().ToString("N");
        string shared = $"Shared archive {unique}";
        string twice = $"Twice archive {unique}";
        string again = $"Again archive {unique}";

        async Task<int> RepositoriesNamedAsync(string name)
        {
            using IServiceScope scope = factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().Repositories.CountAsync(r => r.Name == name, ct);
        }

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = $"Register {unique}", holdings = new[] { new { repositoryName = shared } } },
            citation = new { locator = "no. 1", repositories = new[] { new { repositoryName = shared, locator = "f. 1" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement body = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = body.GetProperty("citationId").GetGuid();
        Guid sourceId = body.GetProperty("sourceId").GetGuid();
        Assert.Equal(1, await RepositoriesNamedAsync(shared));
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            Holding holding = await db.Holdings.SingleAsync(h => h.SourceId == sourceId, ct);
            Assert.Equal(await db.Repositories.Where(r => r.Name == shared).Select(r => r.Id).SingleAsync(ct), holding.RepositoryId);
            CitationHolding copy = await db.CitationHoldings.SingleAsync(c => c.CitationId == citationId, ct);
            Assert.Equal(holding.Id, copy.HoldingId);
            Assert.Equal("f. 1", copy.Locator);
        }

        int sources = await CountAsync(factory, db => db.Sources, ct);
        HttpResponseMessage listedTwice = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = $"Register two {unique}", holdings = new[] { new { repositoryName = twice } } },
            citation = new { locator = "no. 2", repositories = new[] { new { repositoryName = twice, locator = "f. 1" }, new { repositoryName = twice, locator = "f. 2" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, listedTwice.StatusCode);
        JsonElement refusal = await listedTwice.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("invalid_value", refusal.GetProperty("code").GetString());
        Assert.Equal("A citation lists a repository once.", refusal.GetProperty("message").GetString());
        Assert.Equal(0, await RepositoriesNamedAsync(twice));
        Assert.Equal(sources, await CountAsync(factory, db => db.Sources, ct));

        HttpResponseMessage onStored = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            sourceId,
            citation = new { locator = "no. 3", repositories = new[] { new { repositoryName = again, locator = "f. 1" }, new { repositoryName = again, locator = "f. 2" } } },
        }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, onStored.StatusCode);
        refusal = await onStored.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("invalid_value", refusal.GetProperty("code").GetString());
        Assert.Equal("A citation lists a repository once.", refusal.GetProperty("message").GetString());
        Assert.Equal(0, await RepositoriesNamedAsync(again));
    }

    [Fact]
    public async Task New_facts_saved_together_take_their_orders_from_what_was_stored_before_the_save()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid a = default;
        Guid b = default;
        Guid c = default;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            Actor actor = await TestActors.ForUserAsync(scope.ServiceProvider, user.UserName!, ct);
            await TestWrites.RunAsync(
                scope.ServiceProvider,
                actor,
                async (writes, token) =>
                {
                    a = await writes.CreatePersonAsync("male", null, token);
                    b = await writes.CreatePersonAsync("female", null, token);
                    c = await writes.CreatePersonAsync("male", null, token);
                    Guid orderThree = await writes.CreateFactAsync("marriage", null, null, null, null, 3, null, token);
                    await writes.CreateFactParticipantAsync(orderThree, a, "spouse", null, token);
                    Guid orderZero = await writes.CreateFactAsync("marriage", null, null, null, null, 0, null, token);
                    await writes.CreateFactParticipantAsync(orderZero, b, "spouse", null, token);
                },
                ct);
        }

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = $"Register {Guid.NewGuid():N}" },
            citation = new { locator = "no. 1" },
            names = new object[]
            {
                new { @ref = "a", nameAsWritten = "A", personId = a },
                new { @ref = "b", nameAsWritten = "B", personId = b },
                new { @ref = "c", nameAsWritten = "C", personId = c },
            },
            facts = new object[]
            {
                new { type = "marriage", participants = new[] { new { name = "a", role = "spouse" }, new { name = "b", role = "spouse" } } },
                new { type = "marriage", participants = new[] { new { name = "b", role = "spouse" }, new { name = "c", role = "spouse" } } },
            },
        }, ct);
        Assert.True(saved.StatusCode == HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(ct));

        using IServiceScope read = factory.Services.CreateScope();
        KapwaDbContext db = read.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<(Guid Person, int Order)> rows = (await db.FactParticipants.AsNoTracking()
            .Where(p => p.PersonId == a || p.PersonId == c)
            .Join(db.Facts, p => p.FactId, f => f.Id, (p, f) => new { p.PersonId, f.Order, f.CreatedAt })
            .ToListAsync(ct)).Select(r => (r.PersonId, r.Order)).ToList();
        Assert.Equal(4, rows.Where(r => r.Person == a).Select(r => r.Order).Max());
        Assert.Equal(1, Assert.Single(rows, r => r.Person == c).Order);
        Assert.Equal(2, rows.Count(r => r.Person == a));
    }

    [Fact]
    public async Task A_save_that_names_another_source_moves_the_citation_and_its_copies()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Task<JsonElement> ReadAsync(string url) => WebTestClient.GetOkAsync(web, url, ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new
            {
                title = "Register A",
                holdings = new[] { new { repositoryName = "FamilySearch" }, new { repositoryName = "Parish B" }, new { repositoryName = "Diocese C" } },
            },
            citation = new
            {
                locator = "f. 4v, no. 3",
                notes = "Seen at the archive.",
                date = "1917-10-14",
                transcription = "Die 3 Maii",
                translations = new[] { new { language = "en", text = "On the 3rd of May" } },
                repositories = new object[]
                {
                    new { repositoryName = "FamilySearch", locator = "image 4", url = "https://records.example/1" },
                    new { repositoryName = "Parish B", locator = "page 9" },
                    new { repositoryName = "Diocese C" },
                },
            },
            names = new object[] { new { @ref = "child", nameAsWritten = "Vicente", person = new { nameAsWritten = "Vicente Pantillana" } } },
            facts = new object[] { new { type = "birth", participants = new[] { new { name = "child", role = "child" } }, date = "1890" } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement savedBody = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = savedBody.GetProperty("citationId").GetGuid();
        Guid sourceA = savedBody.GetProperty("sourceId").GetGuid();

        JsonElement[] copies = (await ReadAsync($"/api/citations/{citationId}")).GetProperty("repositories").EnumerateArray().ToArray();
        JsonElement familySearch = copies.Single(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "FamilySearch");
        JsonElement parish = copies.Single(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish B");
        JsonElement diocese = copies.Single(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Diocese C");
        Guid familySearchCopy = familySearch.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendBytesAsync(web, $"/api/citations/{citationId}/media?citationHoldingId={familySearchCopy}", TestImages.Png(), "image/png", true, ct)).StatusCode);
        JsonElement before = await ReadAsync($"/api/citations/{citationId}");
        Guid imageId = before.GetProperty("media")[0].GetProperty("mediaId").GetGuid();

        HttpResponseMessage other = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new { sourceId = sourceA, citation = new { locator = "no. 4" } }, ct);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Guid otherCitation = (await other.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        HttpResponseMessage target = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register B", holdings = new[] { new { repositoryName = "FamilySearch", note = "Film 1234" } } },
            citation = new { locator = "no. 1" },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, target.StatusCode);
        Guid sourceB = (await target.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("sourceId").GetGuid();
        JsonElement storedB = await ReadAsync($"/api/sources/{sourceB}");
        Guid familySearchHolding = storedB.GetProperty("holdings")[0].GetProperty("id").GetGuid();

        object Citation(string locator = "f. 4v, no. 3", object[]? repositories = null) => new
        {
            locator,
            notes = "Seen at the archive.",
            date = "1917-10-14",
            transcription = "Die 3 Maii",
            repositories,
        };

        // A refused call writes nothing.
        int sources = await CountAsync(factory, db => db.Sources, ct);
        int holdings = await CountAsync(factory, db => db.Holdings, ct);
        HttpResponseMessage both = await PutAsync(web, citationId, new { sourceId = sourceB, source = new { title = "Register D" }, citation = Citation() }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Equal("invalid_value", (await both.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        HttpResponseMessage unknown = await PutAsync(web, citationId, new { sourceId = Guid.NewGuid(), citation = Citation() }, ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal("record_not_found", (await unknown.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(sourceA, (await ReadAsync($"/api/citations/{citationId}")).GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal(sources, await CountAsync(factory, db => db.Sources, ct));
        Assert.Equal(holdings, await CountAsync(factory, db => db.Holdings, ct));

        HttpResponseMessage moved = await PutAsync(web, citationId, new
        {
            sourceId = sourceB,
            citation = Citation(
                repositories:
                [
                    new { id = parish.GetProperty("id").GetGuid(), repositoryId = parish.GetProperty("repositoryId").GetGuid(), locator = "page 10" },
                    new { repositoryName = "Archive D" },
                ]),
            remove = new { citationHoldingIds = new[] { diocese.GetProperty("id").GetGuid() } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);

        JsonElement after = await ReadAsync($"/api/citations/{citationId}");
        Assert.Equal(sourceB, after.GetProperty("source").GetProperty("id").GetGuid());
        foreach (string property in new[] { "locator", "notes", "transcription" })
        {
            Assert.Equal(before.GetProperty("untrusted").GetProperty(property).GetString(), after.GetProperty("untrusted").GetProperty(property).GetString());
        }

        Assert.Equal(before.GetProperty("date").ToString(), after.GetProperty("date").ToString());
        Assert.Equal(before.GetProperty("translations").ToString(), after.GetProperty("translations").ToString());
        Assert.Equal(before.GetProperty("names").ToString(), after.GetProperty("names").ToString());
        Assert.Equal(before.GetProperty("cites").ToString(), after.GetProperty("cites").ToString());
        JsonElement image = Assert.Single(after.GetProperty("media").EnumerateArray());
        Assert.Equal(imageId, image.GetProperty("mediaId").GetGuid());
        Assert.Equal(familySearchCopy, image.GetProperty("citationHoldingId").GetGuid());

        JsonElement[] movedCopies = after.GetProperty("repositories").EnumerateArray().ToArray();
        Assert.Equal(["Archive D", "FamilySearch", "Parish B"], movedCopies.Select(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString()).Order());
        JsonElement movedFamilySearch = movedCopies.Single(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "FamilySearch");
        Assert.Equal(familySearchCopy, movedFamilySearch.GetProperty("id").GetGuid());
        Assert.Equal("image 4", movedFamilySearch.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("https://records.example/1", movedFamilySearch.GetProperty("untrusted").GetProperty("url").GetString());
        Assert.Equal(familySearchHolding, movedFamilySearch.GetProperty("holdingId").GetGuid());
        JsonElement movedParish = movedCopies.Single(c => c.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "Parish B");
        Assert.Equal(parish.GetProperty("id").GetGuid(), movedParish.GetProperty("id").GetGuid());
        Assert.Equal("page 10", movedParish.GetProperty("untrusted").GetProperty("locator").GetString());

        JsonElement readB = await ReadAsync($"/api/sources/{sourceB}");
        JsonElement[] holdingsB = readB.GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(["Archive D", "FamilySearch", "Parish B"], holdingsB.Select(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString()).Order());
        foreach (JsonElement holding in holdingsB)
        {
            string? repository = holding.GetProperty("untrusted").GetProperty("repositoryName").GetString();
            Assert.Equal(repository == "FamilySearch" ? "Film 1234" : null, holding.GetProperty("untrusted").GetProperty("note").GetString());
            Assert.Equal(JsonValueKind.Null, holding.GetProperty("untrusted").GetProperty("url").ValueKind);
        }

        JsonElement readA = await ReadAsync($"/api/sources/{sourceA}");
        Assert.Equal(3, readA.GetProperty("holdings").GetArrayLength());
        Assert.Equal(otherCitation, Assert.Single(readA.GetProperty("citations").EnumerateArray()).GetProperty("citationId").GetGuid());

        // Naming the source it is already under changes nothing.
        int copyUpdates = await CountAsync(factory, db => db.AuditEntries.Where(a => a.RecordType == "citation_holding" && a.OperationType == AuditOperationType.Update), ct);
        int citationUpdates = await CountAsync(factory, db => db.AuditEntries.Where(a => a.RecordType == "citation" && a.RecordId == citationId && a.OperationType == AuditOperationType.Update), ct);
        holdings = await CountAsync(factory, db => db.Holdings, ct);
        HttpResponseMessage same = await PutAsync(web, citationId, new { sourceId = sourceB, citation = Citation() }, ct);
        Assert.Equal(HttpStatusCode.NoContent, same.StatusCode);
        Assert.Equal(sourceB, (await ReadAsync($"/api/citations/{citationId}")).GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal(holdings, await CountAsync(factory, db => db.Holdings, ct));
        Assert.Equal(copyUpdates, await CountAsync(factory, db => db.AuditEntries.Where(a => a.RecordType == "citation_holding" && a.OperationType == AuditOperationType.Update), ct));
        Assert.Equal(citationUpdates, await CountAsync(factory, db => db.AuditEntries.Where(a => a.RecordType == "citation" && a.RecordId == citationId && a.OperationType == AuditOperationType.Update), ct));
    }

    [Fact]
    public async Task A_save_that_gives_a_new_source_makes_it_and_moves_the_citation_there()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/citations", new
        {
            source = new { title = "Register A", holdings = new[] { new { repositoryName = "FamilySearch" } } },
            citation = new
            {
                locator = "f. 4v",
                repositories = new object[] { new { repositoryName = "FamilySearch", locator = "image 4", url = "https://records.example/1" } },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement savedBody = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = savedBody.GetProperty("citationId").GetGuid();
        Guid sourceA = savedBody.GetProperty("sourceId").GetGuid();
        Guid copyId = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("repositories")[0].GetProperty("id").GetGuid();
        Guid repositoryId = (await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("repositories")[0].GetProperty("repositoryId").GetGuid();

        // A new source with a blank title is refused and writes nothing.
        int sources = await CountAsync(factory, db => db.Sources, ct);
        HttpResponseMessage blank = await PutAsync(web, citationId, new { source = new { title = " " }, citation = new { locator = "f. 4v" } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        Assert.Equal("invalid_text", (await blank.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(sources, await CountAsync(factory, db => db.Sources, ct));

        HttpResponseMessage moved = await PutAsync(web, citationId, new
        {
            source = new
            {
                title = "Loon. Marriages 1917",
                notes = "Bound volume.",
                holdings = new object[] { new { repositoryName = "FamilySearch", note = "Film 1234" }, new { repositoryName = "Parish B" } },
            },
            citation = new
            {
                locator = "f. 4v",
                repositories = new object[]
                {
                    new { id = copyId, repositoryId, locator = "image 4", url = "https://records.example/1" },
                    new { repositoryName = "Parish B" },
                },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, moved.StatusCode);

        Assert.Equal(sources + 1, await CountAsync(factory, db => db.Sources, ct));
        Assert.Equal(2, await CountAsync(factory, db => db.Repositories, ct));
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        JsonElement source = after.GetProperty("source");
        Guid sourceNew = source.GetProperty("id").GetGuid();
        Assert.NotEqual(sourceA, sourceNew);
        Assert.Equal("Loon. Marriages 1917", source.GetProperty("untrusted").GetProperty("title").GetString());
        Assert.Equal("Bound volume.", source.GetProperty("untrusted").GetProperty("notes").GetString());

        JsonElement[] holdings = source.GetProperty("holdings").EnumerateArray().ToArray();
        Assert.Equal(2, holdings.Length);
        JsonElement familySearch = holdings.Single(h => h.GetProperty("untrusted").GetProperty("repositoryName").GetString() == "FamilySearch");
        Assert.Equal("Film 1234", familySearch.GetProperty("untrusted").GetProperty("note").GetString());
        JsonElement[] copies = after.GetProperty("repositories").EnumerateArray().ToArray();
        Assert.Equal(2, copies.Length);
        JsonElement movedCopy = copies.Single(c => c.GetProperty("id").GetGuid() == copyId);
        Assert.Equal(familySearch.GetProperty("id").GetGuid(), movedCopy.GetProperty("holdingId").GetGuid());
        Assert.Equal("image 4", movedCopy.GetProperty("untrusted").GetProperty("locator").GetString());
        Assert.Equal("https://records.example/1", movedCopy.GetProperty("untrusted").GetProperty("url").GetString());

        JsonElement readA = await WebTestClient.GetOkAsync(web, $"/api/sources/{sourceA}", ct);
        Assert.Equal(1, readA.GetProperty("holdings").GetArrayLength());
        Assert.Equal(0, readA.GetProperty("citations").GetArrayLength());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Guid[] holdingIds = [.. holdings.Select(h => h.GetProperty("id").GetGuid())];
        List<AuditEntry> entries = await db.AuditEntries
            .Where(a => (a.RecordType == "source" && a.RecordId == sourceNew && a.OperationType == AuditOperationType.Create)
                || (a.RecordType == "holding" && holdingIds.Contains(a.RecordId) && a.OperationType == AuditOperationType.Create)
                || (a.RecordType == "citation" && a.RecordId == citationId && a.OperationType == AuditOperationType.Update && a.BatchId == db.AuditEntries
                    .Where(s => s.RecordType == "source" && s.RecordId == sourceNew).Select(s => s.BatchId).First()))
            .ToListAsync(ct);
        Assert.Equal(4, entries.Count);
        Assert.Single(entries.Select(e => e.BatchId).Distinct());
    }

    private static async Task<int> CountAsync<T>(KapwaApiFactory factory, Func<KapwaDbContext, IQueryable<T>> table, CancellationToken ct)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        return await table(scope.ServiceProvider.GetRequiredService<KapwaDbContext>()).CountAsync(ct);
    }

    [Fact]
    public async Task Saving_a_citation_whole_changes_only_a_names_role()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredCitation citation = await PostBaseCitationAsync(web, first, second, "f. 84, no. 1", ct);

        async Task<JsonElement> NameBAsync() =>
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct)).GetProperty("names").EnumerateArray().Single(n => n.GetProperty("id").GetGuid() == citation.NameIds[1]);

        Assert.False((await NameBAsync()).TryGetProperty("role", out JsonElement none) && none.ValueKind == JsonValueKind.String);

        HttpResponseMessage put = await PutAsync(web, citation.CitationId, new
        {
            citation = Locators("f. 84, no. 1"),
            names = new object[]
            {
                new { @ref = "a", id = citation.NameIds[0], nameAsWritten = "Vicente", personId = first },
                new { @ref = "b", id = citation.NameIds[1], nameAsWritten = "Pedro", role = "witness" },
                new { @ref = "c", id = citation.NameIds[2], nameAsWritten = "Josefa", personId = second },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement changed = await NameBAsync();
        Assert.Equal("witness", changed.GetProperty("role").GetString());
        Assert.Equal("Pedro", changed.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
    }
}
