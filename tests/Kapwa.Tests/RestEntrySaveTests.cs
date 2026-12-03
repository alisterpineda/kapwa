using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class RestEntrySaveTests(PostgresFixture postgres)
{
    private static object NewEntry(Guid father, string entryNumber, string date = "1917-10-14") => new
    {
        source = new { title = "Loon. Baptisms 1917", repositoryName = "FamilySearch", notes = "Bound volume." },
        citation = new { film = "007", imageNumber = "12", entryNumber, folio = "84" },
        names = new object[]
        {
            new { @ref = "child", nameAsWritten = "Vicente", description = "the baptised", person = new { nameAsWritten = "Vicente Pantillana", sex = "male" } },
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
                dateAsWritten = "14 Oct 1917",
                date,
                placeAsWritten = "esta Iglesia",
                quote = "bauticé",
            },
            new { type = "residence", participants = new[] { new { name = "father", role = "subject" } }, placeAsWritten = "Jandig", quote = "vecino de Jandig" },
        },
        relationships = new object[]
        {
            new { kind = "parent_child", from = "father", to = "child", relationshipType = "step", quote = "hijo de Antonio" },
            new { kind = "parent_child", from = "mother", to = "child", quote = "y de Josefa" },
        },
    };

    [Fact]
    public async Task A_new_entry_is_saved_whole_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", NewEntry(father, "461"), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        JsonElement body = await saved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid citationId = body.GetProperty("citationId").GetGuid();
        Guid sourceId = body.GetProperty("sourceId").GetGuid();

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Assert.Equal(sourceId, read.GetProperty("source").GetProperty("id").GetGuid());
        Assert.Equal("FamilySearch", read.GetProperty("source").GetProperty("untrusted").GetProperty("repositoryName").GetString());
        Assert.Equal("Bound volume.", read.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("84", read.GetProperty("untrusted").GetProperty("folio").GetString());

        JsonElement[] names = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).ToArray();
        Assert.Equal(["Vicente", "Antonio", "Josefa", "Pedro"], names.Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal("the baptised", names[0].GetProperty("untrusted").GetProperty("description").GetString());
        Assert.Equal(father, names[1].GetProperty("person").GetProperty("personId").GetGuid());
        Assert.Equal(JsonValueKind.Null, names[3].GetProperty("person").ValueKind);
        Guid childId = names[0].GetProperty("person").GetProperty("personId").GetGuid();
        Guid motherId = names[2].GetProperty("person").GetProperty("personId").GetGuid();

        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        JsonElement[] facts = cites.Where(c => c.GetProperty("targetType").GetString() == "fact").ToArray();
        JsonElement[] relationships = cites.Where(c => c.GetProperty("targetType").GetString() != "fact").ToArray();
        Assert.Equal(2, facts.Length);
        Assert.Equal(2, relationships.Length);
        JsonElement baptism = Assert.Single(facts, f => f.GetProperty("conclusionType").GetString() == "baptism");
        Assert.Equal("14 Oct 1917", baptism.GetProperty("fact").GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        Assert.Equal("1917-10-14", baptism.GetProperty("fact").GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("bauticé", baptism.GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.Equal(childId, Assert.Single(baptism.GetProperty("fact").GetProperty("participants").EnumerateArray()).GetProperty("personId").GetGuid());
        JsonElement residence = Assert.Single(facts, f => f.GetProperty("conclusionType").GetString() == "residence");
        Assert.Equal("Jandig", residence.GetProperty("fact").GetProperty("untrusted").GetProperty("placeAsWritten").GetString());

        JsonElement fatherPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement fatherLink = Assert.Single(fatherPerson.GetProperty("relationships").EnumerateArray());
        Assert.Equal("step", fatherLink.GetProperty("relationshipType").GetString());
        Assert.Equal(childId, fatherLink.GetProperty("otherPerson").GetProperty("personId").GetGuid());
        JsonElement motherPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{motherId}", ct);
        Assert.Equal("birth", Assert.Single(motherPerson.GetProperty("relationships").EnumerateArray()).GetProperty("relationshipType").GetString());

        JsonElement child = await WebTestClient.GetOkAsync(web, $"/api/persons/{childId}", ct);
        Assert.Equal("male", child.GetProperty("sex").GetString());
        Assert.Equal("unknown", child.GetProperty("livingStatus").GetString());
        Assert.Equal("Vicente Pantillana", Assert.Single(child.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        Assert.Empty(child.GetProperty("names")[0].GetProperty("parts").EnumerateArray());

        using IServiceScope scope = factory.Services.CreateScope();
        List<AuditEntry> rows = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries
            .Where(a => a.RecordId == citationId || a.RecordId == childId).ToListAsync(ct);
        Guid batchId = rows.Select(r => r.BatchId).Distinct().Single();
        List<AuditEntry> inBatch = await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
        Assert.All(inBatch, r => Assert.Equal("web", r.ClientName));
        Assert.True(inBatch.Count > 10);
        Assert.Equal(inBatch.Count, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries.CountAsync(a => a.ClientName == "web", ct));
    }

    [Fact]
    public async Task A_relationship_the_tree_already_holds_is_cited_not_made_again()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Pantillana", ct);
        Guid child = await McpTestClient.CreatePersonAsync(client, "Vicente Pantillana", ct);
        await McpTestClient.CallOkAsync(client, "create_conclusion", $$$"""
            {"kind": "relationship", "relationship": {"parentPersonId": "{{{father}}}", "childPersonId": "{{{child}}}", "relationshipType": "adopted"}}
            """, ct);

        object Body(string entryNumber, params object[] relationships) => new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { film = "007", imageNumber = "12", entryNumber },
            names = new object[]
            {
                new { @ref = "father", nameAsWritten = "Antonio", personId = father },
                new { @ref = "child", nameAsWritten = "Vicente", personId = child },
            },
            relationships,
        };

        object Line(string quote) => new { kind = "parent_child", from = "father", to = "child", relationshipType = "birth", quote };

        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", Body("1", Line("hijo de Antonio")), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.Equal("adopted", relationship.GetProperty("relationshipType").GetString());
        JsonElement citation = Assert.Single(relationship.GetProperty("citations").EnumerateArray());
        Assert.Equal(citationId, citation.GetProperty("citationId").GetGuid());
        JsonElement cite = Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct)).GetProperty("cites").EnumerateArray());
        Assert.Equal("adopted", cite.GetProperty("relationship").GetProperty("relationshipType").GetString());

        // Two lines for one pair in one request add two citations and no relationship.
        HttpResponseMessage twice = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", Body("2", Line("uno"), Line("dos")), ct);
        Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/persons/{father}", ct);
        JsonElement same = Assert.Single(after.GetProperty("relationships").EnumerateArray());
        Assert.Equal("adopted", same.GetProperty("relationshipType").GetString());
        Assert.Equal(3, same.GetProperty("citations").GetArrayLength());

        // Two lines for a pair the tree does not hold make one relationship.
        Guid other = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        HttpResponseMessage fresh = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", new
        {
            source = new { title = "Loon. Baptisms 1917" },
            citation = new { film = "007", imageNumber = "12", entryNumber = "3" },
            names = new object[]
            {
                new { @ref = "mother", nameAsWritten = "Josefa", personId = other },
                new { @ref = "child", nameAsWritten = "Vicente", personId = child },
            },
            relationships = new object[]
            {
                new { kind = "parent_child", from = "mother", to = "child", quote = "uno" },
                new { kind = "parent_child", from = "mother", to = "child", quote = "dos" },
            },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        JsonElement mother = await WebTestClient.GetOkAsync(web, $"/api/persons/{other}", ct);
        Assert.Equal(2, Assert.Single(mother.GetProperty("relationships").EnumerateArray()).GetProperty("citations").GetArrayLength());
    }

    [Fact]
    public async Task A_rejected_part_leaves_nothing_written()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid father = await McpTestClient.CreatePersonAsync(client, "Antonio Alagon", ct);

        HttpResponseMessage rejected = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", NewEntry(father, "461", date: "31 Feb 1900"), ct);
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

    private sealed record StoredEntry(Guid CitationId, Guid[] NameIds, Guid BirthLink, Guid BirthId, Guid RelationshipLink);

    // An entry with names A (linked to the first person), B (a name only) and C (linked to the second), a birth of A and a parent-child relationship from C to A.
    private static async Task<StoredEntry> PostBaseEntryAsync(HttpClient web, Guid first, Guid second, string entryNumber, CancellationToken ct)
    {
        HttpResponseMessage saved = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", new
        {
            source = new { title = "Loon. Baptisms " + entryNumber },
            citation = new { film = "007", imageNumber = "12", entryNumber },
            names = new object[]
            {
                new { @ref = "a", nameAsWritten = "Vicente", personId = first },
                new { @ref = "b", nameAsWritten = "Pedro" },
                new { @ref = "c", nameAsWritten = "Josefa", personId = second },
            },
            facts = new object[]
            {
                new { type = "birth", participants = new[] { new { name = "a", role = "child" } }, dateAsWritten = "1890", date = "1890", quote = "nacio" },
            },
            relationships = new object[] { new { kind = "parent_child", from = "c", to = "a", quote = "hijo de Josefa" } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Guid citationId = (await saved.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("citationId").GetGuid();
        return await ReadStoredAsync(web, citationId, ct);
    }

    private static async Task<StoredEntry> ReadStoredAsync(HttpClient web, Guid citationId, CancellationToken ct)
    {
        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citationId}", ct);
        Guid[] nameIds = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).Select(n => n.GetProperty("id").GetGuid()).ToArray();
        JsonElement birth = read.GetProperty("cites").EnumerateArray().First(c => c.GetProperty("conclusionType").GetString() == "birth");
        JsonElement relationship = read.GetProperty("cites").EnumerateArray().First(c => c.GetProperty("targetType").GetString() != "fact");
        return new StoredEntry(citationId, nameIds, birth.GetProperty("citationLinkId").GetGuid(), birth.GetProperty("targetId").GetGuid(), relationship.GetProperty("citationLinkId").GetGuid());
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient web, Guid citationId, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/entries/{citationId}", body, ct);

    private static object Locators(string entryNumber) => new { film = "007", imageNumber = "12", entryNumber };

    [Fact]
    public async Task One_request_edits_adds_and_removes_and_leaves_the_rest()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredEntry entry = await PostBaseEntryAsync(web, first, second, "1", ct);

        HttpResponseMessage put = await PutAsync(web, entry.CitationId, new
        {
            citation = Locators("1"),
            names = new object[]
            {
                new { @ref = "a", id = entry.NameIds[0], nameAsWritten = "Vicente Alagon y Cruz", personId = first },
                new { @ref = "b", id = entry.NameIds[1], nameAsWritten = "Pedro", person = new { nameAsWritten = "Pedro" } },
            },
            facts = new object[]
            {
                new { citationLinkId = entry.BirthLink, value = (string?)null, dateAsWritten = "abt 1890", date = "abt 1890", quote = "nacido" },
                new { type = "residence", participants = new[] { new { name = "b", role = "subject" } }, placeAsWritten = "Jandig", quote = "vecino" },
            },
            remove = new { nameIds = new[] { entry.NameIds[2] } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{entry.CitationId}", ct);
        JsonElement[] names = read.GetProperty("names").EnumerateArray().OrderBy(n => n.GetProperty("position").GetInt32()).ToArray();
        Assert.Equal(["Vicente Alagon y Cruz", "Pedro"], names.Select(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString()));
        Assert.Equal(first, names[0].GetProperty("person").GetProperty("personId").GetGuid());
        Guid pedro = names[1].GetProperty("person").GetProperty("personId").GetGuid();
        JsonElement pedroPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{pedro}", ct);
        Assert.Equal("Pedro", Assert.Single(pedroPerson.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement[] cites = read.GetProperty("cites").EnumerateArray().ToArray();
        Assert.Equal(3, cites.Length);
        JsonElement birth = Assert.Single(cites, c => c.GetProperty("conclusionType").GetString() == "birth");
        Assert.Equal("nacido", birth.GetProperty("untrusted").GetProperty("quote").GetString());
        Assert.Equal("abt 1890", birth.GetProperty("fact").GetProperty("untrusted").GetProperty("dateAsWritten").GetString());
        Assert.Equal("abt 1890", birth.GetProperty("fact").GetProperty("date").GetProperty("normalized").GetString());
        JsonElement residence = Assert.Single(cites, c => c.GetProperty("conclusionType").GetString() == "residence");
        Assert.Equal("Jandig", residence.GetProperty("fact").GetProperty("untrusted").GetProperty("placeAsWritten").GetString());
        JsonElement relationship = Assert.Single(cites, c => c.GetProperty("targetType").GetString() != "fact");
        Assert.Equal(entry.RelationshipLink, relationship.GetProperty("citationLinkId").GetGuid());
        Assert.Equal("hijo de Josefa", relationship.GetProperty("untrusted").GetProperty("quote").GetString());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> web2 = await db.AuditEntries.Where(a => a.ClientName == "web" && a.RecordId == entry.NameIds[1]).ToListAsync(ct);
        Assert.Equal(2, web2.Select(a => a.BatchId).Distinct().Count());
        Guid putBatch = web2.OrderBy(a => a.Id).Last().BatchId;
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == entry.BirthId, ct) > 0);
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == entry.NameIds[2], ct) > 0);
        Assert.True(await db.AuditEntries.CountAsync(a => a.BatchId == putBatch && a.RecordId == entry.NameIds[0], ct) > 0);

        // A request that changes nothing writes nothing.
        int before = await db.AuditEntries.CountAsync(ct);
        HttpResponseMessage same = await PutAsync(web, entry.CitationId, new { citation = Locators("1") }, ct);
        Assert.Equal(HttpStatusCode.NoContent, same.StatusCode);
        Assert.Equal(before, await db.AuditEntries.CountAsync(ct));

        // An ID that no longer exists is refused.
        HttpResponseMessage gone = await PutAsync(web, entry.CitationId, new { citation = Locators("1"), remove = new { nameIds = new[] { entry.NameIds[2] } } }, ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_removed_citation_keeps_or_takes_its_conclusion_as_asked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredEntry entry = await PostBaseEntryAsync(web, first, second, "1", ct);

        HttpResponseMessage kept = await PutAsync(web, entry.CitationId, new { citation = Locators("1"), remove = new { citationLinkIds = new[] { entry.RelationshipLink } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, kept.StatusCode);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        JsonElement relationship = Assert.Single(person.GetProperty("relationships").EnumerateArray());
        Assert.True(relationship.GetProperty("unsourced").GetBoolean());
        Assert.Equal(0, relationship.GetProperty("citations").GetArrayLength());
        Assert.DoesNotContain(
            (await WebTestClient.GetOkAsync(web, $"/api/citations/{entry.CitationId}", ct)).GetProperty("cites").EnumerateArray(),
            c => c.GetProperty("targetType").GetString() != "fact");

        Guid third = await McpTestClient.CreatePersonAsync(client, "Pedro Reyes", ct);
        Guid fourth = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        StoredEntry other = await PostBaseEntryAsync(web, third, fourth, "2", ct);
        HttpResponseMessage taken = await PutAsync(web, other.CitationId, new { citation = Locators("2"), remove = new { citationLinkIdsWithConclusion = new[] { other.BirthLink } } }, ct);
        Assert.Equal(HttpStatusCode.NoContent, taken.StatusCode);
        JsonElement thirdPerson = await WebTestClient.GetOkAsync(web, $"/api/persons/{third}", ct);
        Assert.DoesNotContain(thirdPerson.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        Assert.Single((await WebTestClient.GetOkAsync(web, $"/api/citations/{other.CitationId}", ct)).GetProperty("cites").EnumerateArray());

        // The first person's birth was never removed.
        Assert.Contains(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
    }

    [Fact]
    public async Task A_conclusion_another_entry_cites_is_not_removed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredEntry entry = await PostBaseEntryAsync(web, first, second, "1", ct);

        HttpResponseMessage citing = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/entries", new
        {
            source = new { title = "Loon. Burials" },
            citation = Locators("9"),
            names = new object[] { new { @ref = "a", nameAsWritten = "Vicente", personId = first } },
            facts = new object[] { new { factId = entry.BirthId, quote = "tambien" } },
        }, ct);
        Assert.Equal(HttpStatusCode.OK, citing.StatusCode);

        HttpResponseMessage refused = await PutAsync(web, entry.CitationId, new { citation = Locators("1"), remove = new { citationLinkIdsWithConclusion = new[] { entry.BirthLink } } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("cited_elsewhere", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        JsonElement birth = Assert.Single(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        Assert.Equal(2, birth.GetProperty("citations").GetArrayLength());
    }

    [Fact]
    public async Task A_fact_the_entry_cites_twice_goes_once()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid first = await McpTestClient.CreatePersonAsync(client, "Vicente Alagon", ct);
        Guid second = await McpTestClient.CreatePersonAsync(client, "Josefa Cruz", ct);
        StoredEntry entry = await PostBaseEntryAsync(web, first, second, "1", ct);

        HttpResponseMessage added = await PutAsync(web, entry.CitationId, new
        {
            citation = Locators("1"),
            facts = new object[] { new { factId = entry.BirthId, quote = "otra vez" } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{entry.CitationId}", ct);
        Guid[] links = read.GetProperty("cites").EnumerateArray().Where(c => c.GetProperty("targetId").GetGuid() == entry.BirthId)
            .Select(c => c.GetProperty("citationLinkId").GetGuid()).ToArray();
        Assert.Equal(2, links.Length);

        HttpResponseMessage partial = await PutAsync(web, entry.CitationId, new { citation = Locators("1"), remove = new { citationLinkIdsWithConclusion = new[] { links[0] } } }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, partial.StatusCode);
        Assert.Equal("invalid_value", (await partial.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        JsonElement unchanged = await WebTestClient.GetOkAsync(web, $"/api/citations/{entry.CitationId}", ct);
        Assert.Equal(2, unchanged.GetProperty("cites").EnumerateArray().Count(c => c.GetProperty("targetId").GetGuid() == entry.BirthId));

        HttpResponseMessage both = await PutAsync(web, entry.CitationId, new
        {
            citation = Locators("1"),
            remove = new { citationLinkIds = new[] { links[1] }, citationLinkIdsWithConclusion = new[] { links[0] } },
        }, ct);
        Assert.Equal(HttpStatusCode.NoContent, both.StatusCode);
        JsonElement person = await WebTestClient.GetOkAsync(web, $"/api/persons/{first}", ct);
        Assert.DoesNotContain(person.GetProperty("facts").EnumerateArray(), f => f.GetProperty("type").GetString() == "birth");
        JsonElement after = await WebTestClient.GetOkAsync(web, $"/api/citations/{entry.CitationId}", ct);
        Assert.DoesNotContain(after.GetProperty("cites").EnumerateArray(), c => c.GetProperty("targetId").GetGuid() == entry.BirthId);
    }
}
