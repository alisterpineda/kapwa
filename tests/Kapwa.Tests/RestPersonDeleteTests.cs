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

public class RestPersonDeleteTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Deleting_a_person_removes_what_hangs_off_them_in_one_batch_and_leaves_everyone_else_whole()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        LoadedCitation citation = await TestCitations.LoadMarriageAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        Guid antonio = citation.Persons["groom"];
        Guid aleja = citation.Persons["bride"];
        Guid agustin = citation.Persons["groomFather"];

        JsonElement alejaBefore = await WebTestClient.GetOkAsync(web, $"/api/persons/{aleja}", ct);
        JsonElement agustinBefore = await WebTestClient.GetOkAsync(web, $"/api/persons/{agustin}", ct);
        string[] FactTypes(JsonElement person) => person.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("type").GetString()!).ToArray();
        int Relationships(JsonElement person) => person.GetProperty("relationships").GetArrayLength();
        Assert.Contains("marriage", FactTypes(alejaBefore));
        int alejaRelationships = Relationships(alejaBefore);
        int agustinRelationships = Relationships(agustinBefore);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.DeleteAsync($"/api/persons/{antonio}", ct)).StatusCode);
        using HttpRequestMessage noToken = new(HttpMethod.Delete, $"/api/persons/{antonio}");
        Assert.Equal(HttpStatusCode.BadRequest, (await web.SendAsync(noToken, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{Guid.NewGuid()}", null, ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(web, HttpMethod.Delete, $"/api/persons/{antonio}", null, ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync($"/api/persons/{antonio}", ct)).StatusCode);
        JsonElement search = await WebTestClient.GetOkAsync(web, "/api/search?q=antonio", ct);
        Assert.DoesNotContain(search.GetProperty("results").EnumerateArray(), h => h.GetProperty("id").GetGuid() == antonio);

        JsonElement alejaAfter = await WebTestClient.GetOkAsync(web, $"/api/persons/{aleja}", ct);
        string[] alejaFacts = FactTypes(alejaAfter);
        Assert.DoesNotContain("marriage", alejaFacts);
        Assert.Equal(FactTypes(alejaBefore).Where(t => t != "marriage").Order(), alejaFacts.Order());
        Assert.Equal(alejaRelationships - 1, Relationships(alejaAfter));
        Assert.Equal(agustinRelationships - 1, Relationships(await WebTestClient.GetOkAsync(web, $"/api/persons/{agustin}", ct)));

        JsonElement read = await WebTestClient.GetOkAsync(web, $"/api/citations/{citation.CitationId}", ct);
        JsonElement groomName = read.GetProperty("names").EnumerateArray()
            .Single(n => n.GetProperty("untrusted").GetProperty("nameAsWritten").GetString() == "Antonio Alagon");
        Assert.True(!groomName.TryGetProperty("person", out JsonElement linked) || linked.ValueKind == JsonValueKind.Null);
        Assert.DoesNotContain(
            read.GetProperty("cites").EnumerateArray().Where(c => !c.GetProperty("targetDeleted").GetBoolean()),
            c => c.GetProperty("persons").EnumerateArray().Any(p => p.GetProperty("personId").GetGuid() == antonio));
        Assert.Contains(
            read.GetProperty("cites").EnumerateArray(),
            c => c.GetProperty("persons").EnumerateArray().Any(p => p.GetProperty("personId").GetGuid() == aleja));

        JsonElement again = await McpTestClient.CallOkAsync(
            client,
            "find_or_create_person",
            """{"externalId": {"system": "familysearch", "value": "PJJW-YBJ"}, "person": {"nameAsWritten": "Antonio Alagon"}}""",
            ct);
        Assert.True(again.GetProperty("created").GetBoolean());
        Assert.NotEqual(antonio, again.GetProperty("personId").GetGuid());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        List<AuditEntry> deletes = await db.AuditEntries.Where(a => a.ClientName == "web" && a.OperationType != AuditOperationType.Create).ToListAsync(ct);
        Assert.NotEmpty(deletes);
        Assert.Single(deletes.Select(a => a.BatchId).Distinct());
        Assert.Contains(deletes, a => a.OperationType == AuditOperationType.Unlink);
        Assert.Contains(deletes, a => a.OperationType == AuditOperationType.Delete && a.RecordType == "person" && a.RecordId == antonio);
    }
}
