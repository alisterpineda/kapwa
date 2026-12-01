using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpSourceBundleTests(PostgresFixture postgres)
{
    private static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static async Task<Guid> CreateTreeAsync(McpClient client, CancellationToken ct)
    {
        CallToolResult created = await client.CallToolAsync(
            "create_tree",
            new Dictionary<string, object?> { ["name"] = $"tree-{Guid.NewGuid()}" },
            cancellationToken: ct);
        Assert.NotEqual(true, created.IsError);
        return created.StructuredContent!.Value.GetProperty("treeId").GetGuid();
    }

    private static string Bundle(
        Guid treeId,
        string? sourceId = null,
        string imageNumber = "\"7\"",
        string entryNumber = "\"12\"",
        string baptismType = "baptism",
        string secondRole = "child",
        bool baptismPrincipal = true,
        string participantRecordPerson = "dad",
        string recordPersonRef = "kid",
        string? idempotencyKey = null,
        bool bothSources = false)
    {
        string source = sourceId is null || bothSources
            ? """ "source": {"title": "Register A", "templateKey": "anything-goes", "fields": {"shelf": {"row": 3}}}, """
            : "";
        string sourceIdJson = sourceId is null ? "" : $"\"sourceId\": \"{sourceId}\",";
        string imageJson = imageNumber == "null" ? "" : $"\"imageNumber\": {imageNumber},";
        string key = idempotencyKey is null ? "" : $"\"idempotencyKey\": {JsonSerializer.Serialize(idempotencyKey)},";
        return $$$"""
            {
              "treeId": "{{{treeId}}}",
              {{{key}}}
              {{{sourceIdJson}}}
              {{{source}}}
              "citation": {"film": "F", {{{imageJson}}} "entryNumber": {{{entryNumber}}}, "folio": "3", "folioSide": "verso", "accessDate": "2026-11-30", "templateKey": "not-a-template", "fields": {"fee": "P 0.30"}},
              "recordPersons": [
                {"ref": {{{JsonSerializer.Serialize(recordPersonRef)}}}, "nameAsWritten": "Ana"},
                {"ref": "dad", "nameAsWritten": "Luis"},
                {"ref": "gp"}
              ],
              "claims": [
                {"type": "{{{baptismType}}}", "dateAsWritten": "1 de mayo", "informant": "the priest", "participants": [
                  {"recordPerson": "kid", "role": "child", "principal": {{{(baptismPrincipal ? "true" : "false")}}}},
                  {"recordPerson": "gp", "role": "godparent", "roleAsWritten": "madrina"}
                ]},
                {"type": "parent_child", "participants": [
                  {"recordPerson": "{{{participantRecordPerson}}}", "role": "parent"},
                  {"recordPerson": "kid", "role": "{{{secondRole}}}"}
                ]}
              ]
            }
            """;
    }

    [Fact]
    public async Task Add_source_bundle_loads_a_source_citation_record_persons_and_claims_as_one_batch()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await CreateTreeAsync(client, ct);

        CallToolResult result = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId), ct);

        Assert.NotEqual(true, result.IsError);
        JsonElement content = result.StructuredContent!.Value;
        Guid batchId = content.GetProperty("batchId").GetGuid();
        Guid sourceId = content.GetProperty("sourceId").GetGuid();
        Guid citationId = content.GetProperty("citationId").GetGuid();
        JsonElement recordPersons = content.GetProperty("recordPersons");
        Assert.Equal(["kid", "dad", "gp"], recordPersons.EnumerateArray().Select(r => r.GetProperty("ref").GetString()));
        Guid gpId = recordPersons[2].GetProperty("id").GetGuid();
        List<Guid> claimIds = content.GetProperty("claimIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        Assert.Equal(2, claimIds.Count);

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        Source source = await db.Set<Source>().SingleAsync(s => s.Id == sourceId, ct);
        Assert.Equal("anything-goes", source.TemplateKey);
        Citation citation = await db.Set<Citation>().SingleAsync(c => c.Id == citationId, ct);
        Assert.Contains("P 0.30", citation.Fields);
        Assert.Equal("verso", citation.FolioSide);
        Assert.Equal(new DateOnly(2026, 11, 30), citation.AccessDate);
        Assert.Equal(source.Id, citation.SourceId);
        Assert.Equal("baptism", (await db.Set<Claim>().SingleAsync(c => c.Id == claimIds[0], ct)).Type);
        Assert.Equal("parent_child", (await db.Set<Claim>().SingleAsync(c => c.Id == claimIds[1], ct)).Type);
        ClaimParticipant godparent = await db.Set<ClaimParticipant>().SingleAsync(p => p.Role == "godparent", ct);
        Assert.Equal(gpId, godparent.RecordPersonId);

        List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct);
        Assert.Equal(11, audit.Count);
        Assert.All(audit, a => Assert.Equal(1, a.VersionAfter));
    }

    [Fact]
    public async Task Add_source_bundle_refuses_a_duplicate_citation_and_malformed_bundles_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await CreateTreeAsync(client, ct);

        CallToolResult first = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId), ct);
        Assert.NotEqual(true, first.IsError);
        string sourceId = first.StructuredContent!.Value.GetProperty("sourceId").GetString()!;

        async Task AssertRefusedAsync(string bundle, string code)
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, "add_source_bundle", bundle, ct);
            Assert.True(refused.IsError);
            Assert.StartsWith(code, Text(refused));
        }

        await AssertRefusedAsync(Bundle(treeId, sourceId), "citation_exists");
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));

        CallToolResult second = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId, sourceId, entryNumber: "\"13\""), ct);
        Assert.NotEqual(true, second.IsError);
        Assert.Equal(sourceId, second.StructuredContent!.Value.GetProperty("sourceId").GetString());

        await AssertRefusedAsync(Bundle(treeId, sourceId, imageNumber: "null", entryNumber: "\"14\""), "natural_key_required");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"15\"", bothSources: true), "invalid_bundle");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"16\"", baptismType: "marriage"), "unknown_type");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"17\"", secondRole: "parent"), "invalid_participants");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"18\"", baptismPrincipal: false), "invalid_participants");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"19\"", participantRecordPerson: "nobody"), "unknown_ref");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"20\"", recordPersonRef: "ki\u0000d", idempotencyKey: "key-nul"), "invalid_text");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"21\"", recordPersonRef: ""), "invalid_text");

        static string With(string bundle, Action<JsonObject> edit)
        {
            JsonObject root = JsonNode.Parse(bundle)!.AsObject();
            edit(root);
            return root.ToJsonString();
        }

        string valid = Bundle(treeId, sourceId, entryNumber: "\"22\"");
        await AssertRefusedAsync(With(valid, b => b["citation"] = null), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["recordPersons"]!.AsArray().Add(null)), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["claims"]!.AsArray().Add(null)), "invalid_bundle");
        await AssertRefusedAsync(With(valid, b => b["claims"]![0]!.AsObject().Remove("participants")), "invalid_participants");
        await AssertRefusedAsync(With(valid, b => b["claims"]![0]!["participants"]!.AsArray().Add(null)), "invalid_participants");

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
    }

    [Fact]
    public async Task Add_source_bundle_with_a_read_only_token_is_refused_before_any_other_check()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        CallToolResult refused = await McpTestClient.CallJsonAsync(
            client, "add_source_bundle", Bundle(Guid.NewGuid(), bothSources: true, sourceId: Guid.NewGuid().ToString()), ct);

        Assert.True(refused.IsError);
        Assert.StartsWith("forbidden_scope", Text(refused));
    }
}