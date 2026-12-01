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

    private static async Task<Guid> CreatePersonAsync(McpClient client, Guid treeId, string name, CancellationToken ct)
    {
        CallToolResult result = await McpTestClient.CallJsonAsync(
            client, "create_conclusion", $$$"""{"treeId": "{{{treeId}}}", "kind": "person", "person": {"nameAsWritten": "{{{name}}}"}}""", ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value.GetProperty("id").GetGuid();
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
        Guid ana = await CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await CreatePersonAsync(client, treeId, "Luis", ct);
        Guid pedro = await CreatePersonAsync(client, treeId, "Pedro", ct);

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

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "IdentityLinks" """, ct));
    }
}