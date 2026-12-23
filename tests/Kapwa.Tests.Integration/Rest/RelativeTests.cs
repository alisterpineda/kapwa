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

public class RelativeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_parent_a_spouse_and_a_child_are_added_as_unsourced_relationships_in_the_right_direction()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<Guid> CreatePersonAsync(string name, string? sex = null)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = name, sex }, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        Guid luz = await CreatePersonAsync("Luz Alagon");
        Guid pedro = await CreatePersonAsync("Pedro Alagon");
        Guid maria = await CreatePersonAsync("Maria Santos");

        JsonElement RelationshipWith(JsonElement page, Guid other) =>
            page.GetProperty("relationships").EnumerateArray().Single(r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == other);

        HttpResponseMessage parent = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{luz}/relatives", new { relation = "parent", personId = pedro }, ct);
        Assert.Equal(HttpStatusCode.OK, parent.StatusCode);
        JsonElement parentBody = await parent.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(pedro, parentBody.GetProperty("personId").GetGuid());

        JsonElement luzPage = await WebTestClient.GetOkAsync(web, $"/api/persons/{luz}", ct);
        JsonElement onLuz = RelationshipWith(luzPage, pedro);
        Assert.Equal(parentBody.GetProperty("relationshipId").GetGuid(), onLuz.GetProperty("id").GetGuid());
        Assert.Equal("child", onLuz.GetProperty("role").GetString());
        Assert.True(onLuz.GetProperty("unsourced").GetBoolean());
        Assert.Equal("birth", onLuz.GetProperty("relationshipType").GetString());
        Assert.Equal(JsonValueKind.Null, onLuz.GetProperty("status").ValueKind);
        JsonElement onPedro = RelationshipWith(await WebTestClient.GetOkAsync(web, $"/api/persons/{pedro}", ct), luz);
        Assert.Equal("parent", onPedro.GetProperty("role").GetString());

        HttpResponseMessage child = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{luz}/relatives",
            new { relation = "child", person = new { nameAsWritten = "Jose Cruz", sex = "male" } }, ct);
        Assert.Equal(HttpStatusCode.OK, child.StatusCode);
        Guid jose = (await child.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("personId").GetGuid();
        JsonElement josePage = await WebTestClient.GetOkAsync(web, $"/api/persons/{jose}", ct);
        Assert.Equal("male", josePage.GetProperty("sex").GetString());
        Assert.Equal("child", RelationshipWith(josePage, luz).GetProperty("role").GetString());
        Assert.Equal("parent", RelationshipWith(await WebTestClient.GetOkAsync(web, $"/api/persons/{luz}", ct), jose).GetProperty("role").GetString());

        async Task AssertRejectedAsync(Guid page, object body, string code)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{page}/relatives", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        HttpResponseMessage again = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{luz}/relatives", new { relation = "parent", personId = pedro }, ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        await AssertRejectedAsync(luz, new { relation = "parent", personId = pedro, person = new { nameAsWritten = "X" } }, "invalid_value");
        await AssertRejectedAsync(luz, new { relation = "parent" }, "invalid_value");
        await AssertRejectedAsync(luz, new { relation = "cousin", personId = pedro }, "invalid_value");

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> rows = await db.AuditEntries.Where(a => a.RecordId == jose || a.RecordType == "relationship").ToListAsync(ct);
        Assert.All(rows, r => Assert.Equal("web", r.ClientId));
        AuditEntry josesCreate = rows.Single(a => a.RecordId == jose && a.OperationType == AuditOperationType.Create);
        Assert.Contains(rows, a => a.RecordType == "relationship" && a.BatchId == josesCreate.BatchId);
    }

    [Fact]
    public async Task A_spouse_is_added_as_an_unsourced_marriage_fact_between_the_two()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<Guid> CreatePersonAsync(string name)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = name }, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        async Task AssertRejectedAsync(Guid page, object body, string code)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{page}/relatives", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Guid luz = await CreatePersonAsync("Luz Alagon");
        Guid maria = await CreatePersonAsync("Maria Santos");

        HttpResponseMessage added = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{luz}/relatives", new { relation = "spouse", personId = maria, notes = "Called husband and wife in the census." }, ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        JsonElement body = await added.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid factId = body.GetProperty("factId").GetGuid();
        Assert.Equal(JsonValueKind.Null, body.GetProperty("relationshipId").ValueKind);
        Assert.Equal(maria, body.GetProperty("personId").GetGuid());

        foreach ((Guid page, Guid other) in new[] { (luz, maria), (maria, luz) })
        {
            JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/persons/{page}", ct);
            JsonElement marriage = read.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("type").GetString() == "marriage");
            Assert.Equal(factId, marriage.GetProperty("id").GetGuid());
            Assert.True(marriage.GetProperty("unsourced").GetBoolean());
            Assert.Equal("Called husband and wife in the census.", marriage.GetProperty("untrusted").GetProperty("notes").GetString());
            Assert.True(!marriage.TryGetProperty("date", out JsonElement date) || date.ValueKind == JsonValueKind.Null);
            JsonElement[] participants = [.. marriage.GetProperty("participants").EnumerateArray()];
            Assert.Equal(2, participants.Length);
            Assert.All(participants, p => Assert.Equal("spouse", p.GetProperty("role").GetString()));
            Assert.Equal(new[] { luz, maria }.Order(), participants.Select(p => p.GetProperty("personId").GetGuid()).Order());
            Assert.DoesNotContain(read.GetProperty("relationships").EnumerateArray(), r => r.GetProperty("otherPerson").GetProperty("personId").GetGuid() == other);
        }

        HttpResponseMessage again = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{maria}/relatives", new { relation = "spouse", personId = luz }, ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        await AssertRejectedAsync(luz, new { relation = "spouse", personId = luz }, "invalid_participants");
        await AssertRejectedAsync(luz, new { relation = "spouse", personId = maria, relationshipType = "unknown" }, "invalid_value");
        await AssertRejectedAsync(luz, new { relation = "spouse", personId = maria, status = "challenged" }, "invalid_value");

        HttpResponseMessage created = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{luz}/relatives", new { relation = "spouse", person = new { nameAsWritten = "Ana Reyes" } }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement createdBody = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid ana = createdBody.GetProperty("personId").GetGuid();
        Guid secondFact = createdBody.GetProperty("factId").GetGuid();

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Assert.Equal(2, (await db.Facts.SingleAsync(f => f.Id == secondFact, ct)).Order);
        List<AuditEntry> rows = await db.AuditEntries.Where(a => a.RecordId == ana || a.RecordId == secondFact).ToListAsync(ct);
        Guid batchId = rows.Single(a => a.RecordId == ana && a.OperationType == AuditOperationType.Create).BatchId;
        Assert.Equal(batchId, rows.Single(a => a.RecordId == secondFact && a.OperationType == AuditOperationType.Create).BatchId);
    }

    [Fact]
    public async Task A_partner_is_added_as_an_unsourced_partnership_and_a_second_couple_with_them_is_saved()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        async Task<Guid> CreatePersonAsync(string name)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = name }, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        }

        async Task AssertRejectedAsync(Guid page, object body, string code)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{page}/relatives", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        Guid luz = await CreatePersonAsync("Luz Alagon");
        Guid pedro = await CreatePersonAsync("Pedro Santos");
        Guid ana = await CreatePersonAsync("Ana Reyes");

        HttpResponseMessage added = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{luz}/relatives", new { relation = "spouse", personId = pedro, factType = "partnership" }, ct);
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid factId = (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("factId").GetGuid();

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/persons/{luz}", ct);
        JsonElement partnership = read.GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == factId);
        Assert.Equal("partnership", partnership.GetProperty("type").GetString());
        Assert.True(partnership.GetProperty("unsourced").GetBoolean());
        Assert.True(!partnership.TryGetProperty("date", out JsonElement date) || date.ValueKind == JsonValueKind.Null);
        JsonElement[] participants = [.. partnership.GetProperty("participants").EnumerateArray()];
        Assert.All(participants, p => Assert.Equal("partner", p.GetProperty("role").GetString()));
        Assert.Equal(new[] { luz, pedro }.Order(), participants.Select(p => p.GetProperty("personId").GetGuid()).Order());
        Assert.Equal("partner", Assert.Single(read.GetProperty("couples").EnumerateArray()).GetProperty("relation").GetString());

        HttpResponseMessage married = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{pedro}/relatives", new { relation = "spouse", personId = luz, factType = "marriage" }, ct);
        Assert.Equal(HttpStatusCode.OK, married.StatusCode);
        await AssertRejectedAsync(luz, new { relation = "spouse", personId = ana, factType = "divorce" }, "invalid_value");
        await AssertRejectedAsync(luz, new { relation = "parent", personId = ana, factType = "partnership" }, "invalid_value");
    }

    [Fact]
    public async Task A_parent_added_with_a_citation_is_cited_in_the_same_batch_and_an_unknown_citation_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        HttpResponseMessage createdChild = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Luz Alagon" }, ct);
        Guid child = (await createdChild.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        Task<HttpResponseMessage> AddAsync(Guid page, object body) =>
            WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{page}/relatives", body, ct);

        HttpResponseMessage added = await AddAsync(child, new
        {
            relation = "parent",
            person = new { nameAsWritten = "Pedro Alagon" },
            status = "challenged",
            citations = new[] { new { citationId = baptism.CitationId } },
            notes = "Named as father in the margin only.",
        });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid relationshipId = (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("relationshipId").GetGuid();

        JsonElement relationship = (await WebTestClient.GetOkAsync(web, $"/api/persons/{child}", ct)).GetProperty("relationships").EnumerateArray().Single();
        Assert.Equal(relationshipId, relationship.GetProperty("id").GetGuid());
        Assert.Equal("challenged", relationship.GetProperty("status").GetString());
        Assert.Equal("Named as father in the margin only.", relationship.GetProperty("untrusted").GetProperty("notes").GetString());
        JsonElement link = relationship.GetProperty("citations").EnumerateArray().Single();
        Assert.Equal(baptism.CitationId, link.GetProperty("citationId").GetGuid());
        JsonElement cite = (await WebTestClient.GetOkAsync(web, $"/api/citations/{baptism.CitationId}", ct)).GetProperty("cites").EnumerateArray()
            .Single(c => c.GetProperty("citationLinkId").GetGuid() == link.GetProperty("citationLinkId").GetGuid());
        Assert.Equal(relationshipId, cite.GetProperty("targetId").GetGuid());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> rows = await db.AuditEntries.Where(a => a.RecordId == relationshipId || a.RecordType == "citation_link").ToListAsync(ct);
        Guid batchId = rows.Single(a => a.RecordId == relationshipId && a.OperationType == AuditOperationType.Create).BatchId;
        Assert.Single(rows, a => a.RecordType == "citation_link" && a.BatchId == batchId);

        int relationships = await db.Relationships.CountAsync(ct);
        int people = await db.Persons.CountAsync(ct);
        HttpResponseMessage unknown = await AddAsync(child, new { relation = "parent", person = new { nameAsWritten = "Juan Alagon" }, citations = new[] { new { citationId = Guid.NewGuid() } } });
        Assert.True((int)unknown.StatusCode is >= 400 and < 500);
        Assert.Equal(relationships, await db.Relationships.CountAsync(ct));
        Assert.Equal(people, await db.Persons.CountAsync(ct));

        HttpResponseMessage spouse = await AddAsync(child, new { relation = "spouse", person = new { nameAsWritten = "Ana Reyes" }, citations = new[] { new { citationId = baptism.CitationId } } });
        Assert.Equal(HttpStatusCode.BadRequest, spouse.StatusCode);
        Assert.Equal("invalid_value", (await spouse.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal(people, await db.Persons.CountAsync(ct));
        Assert.False(await db.Facts.AnyAsync(f => f.Type == "marriage", ct));
    }
}