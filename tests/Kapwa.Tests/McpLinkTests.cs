using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpLinkTests(PostgresFixture postgres)
{
    private static async Task<Dictionary<string, Guid>> LoadBundleAsync(McpClient client, Guid treeId, string refs, string film, CancellationToken ct)
    {
        string[] names = refs.Split(',');
        string recordPersons = string.Join(",", names.Select(n => $$"""{"ref": "{{n}}", "nameAsWritten": "{{n}}"}"""));
        CallToolResult result = await McpTestClient.CallJsonAsync(
            client,
            "add_source_bundle",
            $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register {{{film}}}"},
              "citation": {"film": "{{{film}}}", "imageNumber": "1", "entryNumber": "1"},
              "recordPersons": [{{{recordPersons}}}],
              "claims": [
                {"type": "baptism", "participants": [{"recordPerson": "{{{names[0]}}}", "role": "child", "principal": true}]}
              ]
            }
            """,
            ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value.GetProperty("recordPersons").EnumerateArray()
            .ToDictionary(r => r.GetProperty("ref").GetString()!, r => r.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Link_record_persons_writes_asserted_links_and_allows_one_per_record_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Dictionary<string, Guid> first = await LoadBundleAsync(client, treeId, "kid,dad", "F1", ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, treeId, "Pedro", ct);

        CallToolResult linked = await McpTestClient.CallJsonAsync(
            client,
            "link_record_persons",
            $$$"""
            {"treeId": "{{{treeId}}}", "links": [
              {"recordPersonId": "{{{first["kid"]}}}", "personId": "{{{ana}}}", "confidence": "high", "reasoning": "same entry"},
              {"recordPersonId": "{{{first["dad"]}}}", "personId": "{{{luis}}}", "confidence": "medium"}
            ]}
            """,
            ct);

        Assert.NotEqual(true, linked.IsError);
        JsonElement content = linked.StructuredContent!.Value;
        Guid batchId = content.GetProperty("batchId").GetGuid();
        List<Guid> linkIds = content.GetProperty("linkIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal(2, linkIds.Count);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            db.CurrentTreeId = treeId;
            IdentityLink kidLink = await db.IdentityLinks.SingleAsync(l => l.Id == linkIds[0], ct);
            IdentityLink dadLink = await db.IdentityLinks.SingleAsync(l => l.Id == linkIds[1], ct);
            Assert.Equal((first["kid"], ana, "high", "same entry", "asserted"), (kidLink.RecordPersonId, kidLink.PersonId, kidLink.Confidence, kidLink.Reasoning, kidLink.Status));
            Assert.Equal((first["dad"], luis, "medium", null, "asserted"), (dadLink.RecordPersonId, dadLink.PersonId, dadLink.Confidence, dadLink.Reasoning, dadLink.Status));

            List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
            Assert.Equal(2, audit.Count);
            Assert.All(audit, a =>
            {
                Assert.Equal("identity_link", a.RecordType);
                Assert.Equal(AuditOperationType.Link, a.OperationType);
            });
        }

        async Task AssertRefusedAsync(string links, string code)
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, "link_record_persons", $$$"""{"treeId": "{{{treeId}}}", "links": {{{links}}}}""", ct);
            Assert.True(refused.IsError);
            Assert.StartsWith(code, McpTestClient.Text(refused));
        }

        await AssertRefusedAsync($$$"""[{"recordPersonId": "{{{first["kid"]}}}", "personId": "{{{pedro}}}", "confidence": "low"}]""", "already_linked");

        Dictionary<string, Guid> second = await LoadBundleAsync(client, treeId, "kid2", "F2", ct);
        await AssertRefusedAsync(
            $$$"""
            [{"recordPersonId": "{{{second["kid2"]}}}", "personId": "{{{pedro}}}", "confidence": "low"},
             {"recordPersonId": "{{{first["dad"]}}}", "personId": "{{{pedro}}}", "confidence": "low"}]
            """,
            "already_linked");
        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "IdentityLinks" WHERE "RecordPersonId" = '{second["kid2"]}' """, ct));

        await AssertRefusedAsync($$$"""[{"recordPersonId": "{{{second["kid2"]}}}", "personId": "{{{pedro}}}", "confidence": "certain"}]""", "invalid_value");
        await AssertRefusedAsync($$$"""[{"recordPersonId": "{{{second["kid2"]}}}", "personId": "{{{Guid.NewGuid()}}}", "confidence": "low"}]""", "record_not_found");
        await AssertRefusedAsync("[]", "empty_batch");
        await AssertRefusedAsync("null", "empty_batch");
        await AssertRefusedAsync("[null]", "invalid_value");

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));
    }

    [Fact]
    public async Task Linking_the_same_pair_again_writes_nothing_and_a_different_person_is_still_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Dictionary<string, Guid> rp = await LoadBundleAsync(client, treeId, "r1,r2,r3,r4", "F1", ct);
        Guid p1 = await McpTestClient.CreatePersonAsync(client, treeId, "P1", ct);
        Guid p2 = await McpTestClient.CreatePersonAsync(client, treeId, "P2", ct);
        Guid p3 = await McpTestClient.CreatePersonAsync(client, treeId, "P3", ct);
        Guid p4 = await McpTestClient.CreatePersonAsync(client, treeId, "P4", ct);

        string Link(string name, Guid person) => $$$"""{"recordPersonId": "{{{rp[name]}}}", "personId": "{{{person}}}", "confidence": "high"}""";
        Task<CallToolResult> CallAsync(params string[] links) =>
            McpTestClient.CallJsonAsync(client, "link_record_persons", $$$"""{"treeId": "{{{treeId}}}", "links": [{{{string.Join(",", links)}}}]}""", ct);

        CallToolResult initial = await CallAsync(Link("r1", p1), Link("r2", p2));
        Assert.NotEqual(true, initial.IsError);
        List<Guid> initialIds = initial.StructuredContent!.Value.GetProperty("linkIds").EnumerateArray().Select(e => e.GetGuid()).ToList();

        long links = await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct);
        long audit = await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct);

        CallToolResult mixed = await CallAsync(Link("r1", p1), Link("r3", p3));
        Assert.NotEqual(true, mixed.IsError);
        List<Guid> mixedIds = mixed.StructuredContent!.Value.GetProperty("linkIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal(2, mixedIds.Count);
        Assert.Equal(initialIds[0], mixedIds[0]);
        Assert.NotEqual(initialIds[0], mixedIds[1]);
        Assert.Equal(links + 1, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));
        Assert.Equal(audit + 1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        links++;
        audit++;
        CallToolResult same = await CallAsync(Link("r1", p1));
        Assert.NotEqual(true, same.IsError);
        Assert.False(same.StructuredContent!.Value.TryGetProperty("batchId", out JsonElement batchId) && batchId.ValueKind != JsonValueKind.Null);
        Assert.Equal(initialIds[0], same.StructuredContent!.Value.GetProperty("linkIds")[0].GetGuid());
        Assert.Equal(links, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));
        Assert.Equal(audit, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" """, ct));

        CallToolResult refused = await CallAsync(Link("r1", p2), Link("r4", p4));
        Assert.True(refused.IsError);
        Assert.StartsWith("already_linked", McpTestClient.Text(refused));
        Assert.Equal(0, await testDb.CountAsync($"""SELECT count(*) FROM "IdentityLinks" WHERE "RecordPersonId" = '{rp["r4"]}' """, ct));
        Assert.Equal(links, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));

        // A pair given twice in one call is linked once, and both entries get that link's ID.
        CallToolResult repeated = await CallAsync(Link("r4", p4), Link("r4", p4));
        Assert.NotEqual(true, repeated.IsError);
        List<Guid> repeatedIds = repeated.StructuredContent!.Value.GetProperty("linkIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal(2, repeatedIds.Count);
        Assert.Equal(repeatedIds[0], repeatedIds[1]);
        Assert.Equal(links + 1, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));

        Dictionary<string, Guid> more = await LoadBundleAsync(client, treeId, "r5", "F2", ct);
        CallToolResult twoPersons = await McpTestClient.CallJsonAsync(
            client,
            "link_record_persons",
            $$$"""
            {"treeId": "{{{treeId}}}", "links": [
              {"recordPersonId": "{{{more["r5"]}}}", "personId": "{{{p1}}}", "confidence": "high"},
              {"recordPersonId": "{{{more["r5"]}}}", "personId": "{{{p2}}}", "confidence": "high"}]}
            """,
            ct);
        Assert.True(twoPersons.IsError);
        Assert.StartsWith("already_linked", McpTestClient.Text(twoPersons));
        Assert.Equal(links + 1, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));
    }
}