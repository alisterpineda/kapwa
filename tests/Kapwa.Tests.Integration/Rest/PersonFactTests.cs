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

public class PersonFactTests(PostgresFixture postgres)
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
            Assert.Empty(result.GetProperty("citationLinkIds").EnumerateArray());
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
    public async Task A_fact_added_on_a_persons_page_with_citations_is_cited_by_each_in_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation baptism = await TestCitations.LoadBaptismAsync(client, ct);
        LoadedCitation marriage = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        // The baptism given twice is cited once.
        Guid person = await McpTestClient.CreatePersonAsync(client, "Luz Alagon", ct);
        object[] citations =
        [
            new { citationId = baptism.CitationId },
            new { citationId = marriage.CitationId },
            new { citationId = baptism.CitationId },
        ];
        HttpResponseMessage response = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Post, $"/api/persons/{person}/facts", new { type = "residence", citations }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Guid factId = body.GetProperty("factId").GetGuid();
        Guid[] linkIds = [.. body.GetProperty("citationLinkIds").EnumerateArray().Select(l => l.GetGuid())];
        Assert.Equal(2, linkIds.Length);

        JsonElement fact = (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("facts").EnumerateArray()
            .Single(f => f.GetProperty("id").GetGuid() == factId);
        Assert.False(fact.GetProperty("unsourced").GetBoolean());
        JsonElement[] links = [.. fact.GetProperty("citations").EnumerateArray()];
        Assert.Equal(
            new HashSet<Guid> { baptism.CitationId, marriage.CitationId },
            links.Select(l => l.GetProperty("citationId").GetGuid()).ToHashSet());
        Assert.Equal(linkIds.ToHashSet(), links.Select(l => l.GetProperty("citationLinkId").GetGuid()).ToHashSet());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> rows = await db.AuditEntries.Where(a => a.RecordId == factId || linkIds.Contains(a.RecordId)).ToListAsync(ct);
        Guid batchId = rows.Single(a => a.RecordId == factId && a.OperationType == AuditOperationType.Create).BatchId;
        Assert.All(linkIds, linkId => Assert.Equal(batchId, rows.Single(a => a.RecordId == linkId && a.OperationType == AuditOperationType.Link).BatchId));
    }

    [Fact]
    public async Task A_military_service_is_added_edited_and_deleted_on_a_persons_page()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Luz Alagon", ct);
        Guid place = await McpTestClient.CreatePlaceAsync(client, "Laur", null, ct);
        Guid birth = await McpTestClient.AddFactAsync(client, "birth", "child", person, "1920", ct);

        async Task<Guid> AddAsync(object body)
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{person}/facts", body, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("factId").GetGuid();
        }

        async Task<JsonElement[]> FactsAsync() =>
            [.. (await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct)).GetProperty("facts").EnumerateArray()];

        Guid first = await AddAsync(new
        {
            type = "military_service",
            militaryForce = "Luzon Guerrilla Army Forces",
            unit = "Squadron 203",
            rank = "Private",
            date = "bet 1 Nov 1943 and 15 Jan 1945",
            placeId = place,
        });
        Guid second = await AddAsync(new { type = "military_service", unit = "Company K" });

        JsonElement[] services = [.. (await FactsAsync()).Where(f => f.GetProperty("type").GetString() == "military_service")];
        JsonElement read = services.Single(f => f.GetProperty("id").GetGuid() == first);
        Assert.Equal("Luzon Guerrilla Army Forces", TestReads.UntrustedText(read, "militaryForce"));
        Assert.Equal("Squadron 203", TestReads.UntrustedText(read, "unit"));
        Assert.Equal("Private", TestReads.UntrustedText(read, "rank"));
        Assert.Equal("bet 1 Nov 1943 and 15 Jan 1945", read.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(place, read.GetProperty("place").GetProperty("id").GetGuid());
        Assert.True(services.Single(f => f.GetProperty("id").GetGuid() == second).GetProperty("order").GetInt32() > read.GetProperty("order").GetInt32());

        HttpResponseMessage edited = await WebTestClient.SendJsonAsync(
            web, HttpMethod.Put, $"/api/facts/{first}", new { militaryForce = "Luzon Guerrilla Army Forces", rank = "Corporal" }, ct);
        Assert.True(edited.IsSuccessStatusCode);
        read = (await FactsAsync()).Single(f => f.GetProperty("id").GetGuid() == first);
        Assert.Equal("Luzon Guerrilla Army Forces", TestReads.UntrustedText(read, "militaryForce"));
        Assert.Null(TestReads.UntrustedText(read, "unit"));
        Assert.Equal("Corporal", TestReads.UntrustedText(read, "rank"));

        HttpResponseMessage refused = await WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/facts/{birth}", new { rank = "Private" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_value", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage deleted = await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/facts/{first}", null, ct);
        Assert.True(deleted.IsSuccessStatusCode);
        Guid[] left = [.. (await FactsAsync()).Where(f => f.GetProperty("type").GetString() == "military_service").Select(f => f.GetProperty("id").GetGuid())];
        Assert.Equal([second], left);
    }

    [Fact]
    public async Task A_couple_fact_is_added_to_a_person_with_the_other_person_in_the_types_role()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Juan Cruz", ct);
        Guid other = await McpTestClient.CreatePersonAsync(client, "Aleja Ramasola", ct);

        async Task<HttpResponseMessage> PostAsync(object body) =>
            await WebTestClient.SendJsonAsync(web, HttpMethod.Post, $"/api/persons/{person}/facts", body, ct);

        async Task AssertRefusedAsync(object body, string code)
        {
            HttpResponseMessage response = await PostAsync(body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }

        HttpResponseMessage added = await PostAsync(new { type = "divorce", date = "1930", notes = "decree", otherPersonId = other });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Guid divorce = (await added.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("factId").GetGuid();
        HttpResponseMessage engaged = await PostAsync(new { type = "engagement", otherPersonId = other });
        Assert.Equal(HttpStatusCode.OK, engaged.StatusCode);
        Guid engagement = (await engaged.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("factId").GetGuid();

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/persons/{person}", ct);
        JsonElement[] facts = [.. read.GetProperty("facts").EnumerateArray()];
        foreach ((Guid id, string role) in new[] { (divorce, "spouse"), (engagement, "partner") })
        {
            JsonElement fact = facts.Single(f => f.GetProperty("id").GetGuid() == id);
            Assert.True(fact.GetProperty("unsourced").GetBoolean());
            Assert.Equal(
                new HashSet<Guid> { person, other },
                fact.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("personId").GetGuid()).ToHashSet());
            Assert.All(fact.GetProperty("participants").EnumerateArray(), p => Assert.Equal(role, p.GetProperty("role").GetString()));
        }

        Assert.Equal("spouse", read.GetProperty("couples").EnumerateArray().Single().GetProperty("relation").GetString());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        int before = await db.Facts.CountAsync(ct);
        await AssertRefusedAsync(new { type = "divorce", date = "1930" }, "invalid_value");
        await AssertRefusedAsync(new { type = "birth", otherPersonId = other }, "invalid_value");
        await AssertRefusedAsync(new { type = "divorce", otherPersonId = person }, "invalid_participants");
        HttpResponseMessage annulment = await PostAsync(new { type = "annulment" });
        Assert.Equal(
            "An annulment fact is about a couple: give the other person.",
            (await annulment.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("message").GetString());
        HttpResponseMessage occupation = await PostAsync(new { type = "occupation", value = "Farmer", otherPersonId = other });
        Assert.Equal(
            "An occupation fact is about one person, so it takes no other person.",
            (await occupation.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("message").GetString());
        HttpResponseMessage unknown = await PostAsync(new { type = "divorce", otherPersonId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(before, await db.Facts.CountAsync(ct));
    }

    [Fact]
    public async Task Adding_a_fact_on_a_persons_page_refuses_a_pair_type_without_the_other_person_an_unknown_type_a_stray_value_an_unknown_person_and_an_unknown_citation()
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
        HttpResponseMessage unknown = await PostAsync(person, new { type = "birth", citations = new[] { new { citationId = Guid.NewGuid() } } });
        Assert.True((int)unknown.StatusCode is >= 400 and < 500);

        Assert.Equal(before, await db.Facts.CountAsync(ct));
    }
}
