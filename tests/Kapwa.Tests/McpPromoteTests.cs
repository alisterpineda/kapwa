using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpPromoteTests(PostgresFixture postgres)
{
    private static Dictionary<string, Guid> RecordPersons(JsonElement bundle) =>
        bundle.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());

    private static async Task AssertRefusedAsync(McpClient client, string json, string code, CancellationToken ct)
    {
        CallToolResult refused = await McpTestClient.CallJsonAsync(client, "promote_claim", json, ct);
        Assert.True(refused.IsError);
        Assert.StartsWith(code, McpTestClient.Text(refused));
    }

    [Fact]
    public async Task Promote_claim_creates_or_reuses_a_conclusion_and_is_refused_while_a_participant_is_unlinked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonElement first = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register A"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{"ref": "kid"}, {"ref": "dad"}, {"ref": "gp"}],
              "claims": [
                {"type": "baptism", "value": "solemnemente", "dateAsWritten": "1 de mayo", "placeAsWritten": "Iglesia X", "participants": [
                  {"recordPerson": "kid", "role": "child", "principal": true},
                  {"recordPerson": "gp", "role": "godparent", "roleAsWritten": "madrina"}
                ]},
                {"type": "parent_child", "participants": [
                  {"recordPerson": "dad", "role": "parent"},
                  {"recordPerson": "kid", "role": "child"}
                ]}
              ]
            }
            """,
            ct);
        Dictionary<string, Guid> rp = RecordPersons(first);
        Guid sourceId = first.GetProperty("sourceId").GetGuid();
        Guid[] claimIds = first.GetProperty("claimIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
        Guid baptismClaim = claimIds[0];
        Guid parentChildClaim = claimIds[1];
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, treeId, "Rosa", ct);
        await McpTestClient.LinkAsync(client, treeId, rp["kid"], ana, ct);
        await McpTestClient.LinkAsync(client, treeId, rp["dad"], luis, ct);

        TestDb testDb = new(connectionString);
        await AssertRefusedAsync(client, $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}"}""", "participant_not_linked", ct);
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Facts" """, ct));

        await McpTestClient.LinkAsync(client, treeId, rp["gp"], rosa, ct);
        JsonElement promoted = await McpTestClient.CallOkAsync(client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}"}""", ct);
        Assert.Equal("fact", promoted.GetProperty("conclusionKind").GetString());
        Assert.True(promoted.GetProperty("created").GetBoolean());
        Guid factId = promoted.GetProperty("conclusionId").GetGuid();
        Guid supportId = promoted.GetProperty("supportLinkId").GetGuid();
        Guid batchId = promoted.GetProperty("batchId").GetGuid();

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            db.CurrentTreeId = treeId;
            Fact fact = await db.Facts.SingleAsync(f => f.Id == factId, ct);
            Assert.Equal(("baptism", "solemnemente", "1 de mayo", "Iglesia X"), (fact.Type, fact.Value, fact.DateAsWritten, fact.PlaceAsWritten));
            List<FactParticipant> participants = await db.FactParticipants.Where(p => p.FactId == factId).OrderBy(p => p.Role).ToListAsync(ct);
            Assert.Equal(2, participants.Count);
            Assert.Equal((ana, "child", true, null), (participants[0].PersonId, participants[0].Role, participants[0].IsPrincipal, participants[0].RoleAsWritten));
            Assert.Equal((rosa, "godparent", false, "madrina"), (participants[1].PersonId, participants[1].Role, participants[1].IsPrincipal, participants[1].RoleAsWritten));
            SupportLink support = await db.SupportLinks.SingleAsync(s => s.Id == supportId, ct);
            Assert.Equal((baptismClaim, "fact", factId, "supports"), (support.ClaimId, support.TargetType, support.TargetId, support.Stance));

            List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
            Assert.Equal(
                ["fact", "fact_participant", "fact_participant", "support_link"],
                audit.Select(a => a.RecordType).Order(StringComparer.Ordinal));
        }

        JsonElement relationship = await McpTestClient.CallOkAsync(
            client,
            "promote_claim",
            $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{parentChildClaim}}}", "relationshipType": "adopted", "note": "per entry"}""",
            ct);
        Assert.Equal("relationship", relationship.GetProperty("conclusionKind").GetString());
        Guid relationshipId = relationship.GetProperty("conclusionId").GetGuid();
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            db.CurrentTreeId = treeId;
            Relationship stored = await db.Relationships.SingleAsync(r => r.Id == relationshipId, ct);
            Assert.Equal((luis, ana, "adopted", "proven"), (stored.FromPersonId, stored.ToPersonId, stored.RelationshipType, stored.Status));
            SupportLink support = await db.SupportLinks.SingleAsync(s => s.Id == relationship.GetProperty("supportLinkId").GetGuid(), ct);
            Assert.Equal(("per entry", "relationship"), (support.Note, support.TargetType));
        }

        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "sourceId": "{{{sourceId}}}",
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "2"},
              "recordPersons": [{"ref": "kid2"}, {"ref": "dad2"}],
              "claims": [{"type": "parent_child", "participants": [
                {"recordPerson": "dad2", "role": "parent"},
                {"recordPerson": "kid2", "role": "child"}
              ]}]
            }
            """,
            ct);
        Dictionary<string, Guid> rp2 = RecordPersons(second);
        Guid secondClaim = second.GetProperty("claimIds")[0].GetGuid();
        await McpTestClient.LinkAsync(client, treeId, rp2["kid2"], ana, ct);
        await McpTestClient.LinkAsync(client, treeId, rp2["dad2"], luis, ct);

        JsonElement reused = await McpTestClient.CallOkAsync(
            client, "promote_claim", $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{secondClaim}}}", "targetId": "{{{relationshipId}}}"}""", ct);
        Assert.False(reused.GetProperty("created").GetBoolean());
        Assert.Equal(relationshipId, reused.GetProperty("conclusionId").GetGuid());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" """, ct));
        Assert.Equal(2, await testDb.CountAsync($"""SELECT count(*) FROM "SupportLinks" WHERE "TargetId" = '{relationshipId}' """, ct));

        await AssertRefusedAsync(client, $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{secondClaim}}}", "targetId": "{{{factId}}}"}""", "target_not_found", ct);
        await AssertRefusedAsync(client, $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{baptismClaim}}}", "relationshipType": "birth"}""", "invalid_argument", ct);
        await AssertRefusedAsync(
            client,
            $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{secondClaim}}}", "targetId": "{{{relationshipId}}}", "relationshipType": "adopted"}""",
            "invalid_argument",
            ct);
        await AssertRefusedAsync(client, $$$"""{"treeId": "{{{treeId}}}", "claimId": "{{{Guid.NewGuid()}}}"}""", "claim_not_found", ct);
        await AssertRefusedAsync(client, $$$"""{"treeId": "{{{Guid.NewGuid()}}}", "claimId": "{{{baptismClaim}}}"}""", "tree_not_found", ct);
    }
}