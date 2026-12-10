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

public class RestPersonFactTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_fact_added_on_a_persons_page_cites_nothing_and_comes_after_their_facts_of_its_type()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Luz Alagon", ct);
        Guid firstBirth = await McpTestClient.AddFactAsync(client, "birth", "child", person, "1890", ct, order: 0);

        async Task<Guid> AddAsync(object body)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{person}/facts", body, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            JsonElement result = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(JsonValueKind.Null, result.GetProperty("citationLinkId").ValueKind);
            return result.GetProperty("factId").GetGuid();
        }

        Guid secondBirth = await AddAsync(new { type = "birth", date = "abt 1890", notes = "family bible" });
        Guid occupation = await AddAsync(new { type = "occupation", value = "farmer" });

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct);
        JsonElement[] facts = [.. read.GetProperty("facts").EnumerateArray()];
        JsonElement Fact(Guid id) => facts.Single(f => f.GetProperty("id").GetGuid() == id);

        JsonElement[] births = [.. facts.Where(f => f.GetProperty("type").GetString() == "birth")];
        Assert.Equal(2, births.Length);
        Assert.Equal(firstBirth, births.OrderBy(f => f.GetProperty("order").GetInt32()).First().GetProperty("id").GetGuid());
        Assert.True(Fact(secondBirth).GetProperty("order").GetInt32() > Fact(firstBirth).GetProperty("order").GetInt32());
        Assert.Equal("family bible", Fact(secondBirth).GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("farmer", Fact(occupation).GetProperty("untrusted").GetProperty("value").GetString());

        foreach ((Guid id, string role) in new[] { (secondBirth, "child"), (occupation, "subject") })
        {
            JsonElement fact = Fact(id);
            Assert.True(fact.GetProperty("unsourced").GetBoolean());
            Assert.Empty(fact.GetProperty("citations").EnumerateArray());
            JsonElement participant = fact.GetProperty("participants").EnumerateArray().Single();
            Assert.Equal(person, participant.GetProperty("personId").GetGuid());
            Assert.Equal(role, participant.GetProperty("role").GetString());
        }
    }

    [Fact]
    public async Task A_fact_added_on_a_persons_page_with_a_citation_is_cited_by_it_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Luz Alagon", ct);
        HttpResponseMessage response = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{person}/facts", new { type = "residence", citation = new { citationId = baptism.CitationId } }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid factId = body.GetProperty("factId").GetGuid();
        Guid linkId = body.GetProperty("citationLinkId").GetGuid();

        JsonElement fact = (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("facts").EnumerateArray()
            .Single(f => f.GetProperty("id").GetGuid() == factId);
        Assert.False(fact.GetProperty("unsourced").GetBoolean());
        JsonElement link = fact.GetProperty("citations").EnumerateArray().Single();
        Assert.Equal(baptism.CitationId, link.GetProperty("citationId").GetGuid());
        Assert.Equal(linkId, link.GetProperty("citationLinkId").GetGuid());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> rows = await db.AuditEntries.Where(a => a.RecordId == factId || a.RecordId == linkId).ToListAsync(ct);
        Assert.Equal(
            rows.Single(a => a.RecordId == factId && a.OperationType == AuditOperationType.Create).BatchId,
            rows.Single(a => a.RecordId == linkId && a.OperationType == AuditOperationType.Link).BatchId);
    }

    [Fact]
    public async Task Adding_a_fact_on_a_persons_page_refuses_a_marriage_an_unknown_type_a_stray_value_an_unknown_person_and_an_unknown_citation()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Luz Alagon", ct);

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        int before = await db.Facts.CountAsync(ct);

        async Task<HttpResponseMessage> PostAsync(Guid page, object body) =>
            await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{page}/facts", body, ct);

        async Task AssertRefusedAsync(Guid page, object body, HttpStatusCode status, string code)
        {
            HttpResponseMessage response = await PostAsync(page, body);
            Assert.Equal(status, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        await AssertRefusedAsync(person, new { type = "marriage" }, HttpStatusCode.BadRequest, "invalid_value");
        await AssertRefusedAsync(person, new { type = "christening" }, HttpStatusCode.BadRequest, "unknown_type");
        await AssertRefusedAsync(person, new { type = "legitimacy" }, HttpStatusCode.BadRequest, "unknown_type");
        await AssertRefusedAsync(person, new { type = "marital_status" }, HttpStatusCode.BadRequest, "unknown_type");
        await AssertRefusedAsync(person, new { type = "birth", value = "x" }, HttpStatusCode.BadRequest, "invalid_value");
        await AssertRefusedAsync(Guid.NewGuid(), new { type = "birth" }, HttpStatusCode.NotFound, "record_not_found");
        HttpResponseMessage unknown = await PostAsync(person, new { type = "birth", citation = new { citationId = Guid.NewGuid() } });
        Assert.True((int)unknown.StatusCode is >= 400 and < 500);

        Assert.Equal(before, await db.Facts.CountAsync(ct));
    }
}
