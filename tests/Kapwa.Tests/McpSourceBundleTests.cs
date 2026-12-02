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
            ? """ "source": {"title": "Register A", "templateKey": "parish_register", "fields": {"parish": "Maribojoc"}}, """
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
              "citation": {"film": "F", {{{imageJson}}} "entryNumber": {{{entryNumber}}}, "folio": "3", "folioSide": "verso", "accessDate": "2026-11-30", "templateKey": "baptism_entry", "fields": {"feeCura": "P 0.30"}},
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
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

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
        Assert.Equal("parish_register", source.TemplateKey);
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
    public async Task Add_source_bundle_refuses_malformed_bundles_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        CallToolResult first = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId), ct);
        Assert.NotEqual(true, first.IsError);
        string sourceId = first.StructuredContent!.Value.GetProperty("sourceId").GetString()!;

        async Task AssertRefusedAsync(string bundle, string code)
        {
            CallToolResult refused = await McpTestClient.CallJsonAsync(client, "add_source_bundle", bundle, ct);
            Assert.True(refused.IsError);
            Assert.StartsWith(code, McpTestClient.Text(refused));
        }

        CallToolResult second = await McpTestClient.CallJsonAsync(client, "add_source_bundle", Bundle(treeId, sourceId, entryNumber: "\"13\""), ct);
        Assert.NotEqual(true, second.IsError);
        Assert.Equal(sourceId, second.StructuredContent!.Value.GetProperty("sourceId").GetString());

        await AssertRefusedAsync(Bundle(treeId, sourceId, imageNumber: "null", entryNumber: "\"14\""), "natural_key_required");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"15\"", bothSources: true), "invalid_bundle");
        await AssertRefusedAsync(Bundle(treeId, sourceId, entryNumber: "\"16\"", baptismType: "burial"), "unknown_type");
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
        await AssertRefusedAsync(
            With(valid, b =>
            {
                System.Text.Json.Nodes.JsonArray pair = b["claims"]![1]!["participants"]!.AsArray();
                pair[0]!["recordPerson"] = pair[1]!["recordPerson"]!.GetValue<string>();
            }),
            "invalid_participants");

        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
    }

    private static string NamesBundle(Guid treeId, string names, string? extra = null, string entryNumber = "\"1\"") =>
        $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register B"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": {{{entryNumber}}}},
              "names": {{{names}}}{{{(extra is null ? "" : ", " + extra)}}}
            }
            """;

    [Fact]
    public async Task A_bundle_lists_the_names_of_an_entry_and_links_or_creates_their_people()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        long batchesBefore = await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" """, ct);

        string names = $$$$"""
            [
              {"ref": "ana", "nameAsWritten": "Ana", "personId": "{{{{ana}}}}"},
              {"ref": "luis", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "T-1"}}},
              {"ref": "luys", "nameAsWritten": "Luys", "person": {"nameAsWritten": "Luys", "externalId": {"system": "familysearch", "value": "T-1"}}},
              {"ref": "pedro", "nameAsWritten": "Pedro"}
            ]
            """;
        JsonElement result = await McpTestClient.CallOkAsync(client, "add_source_bundle", NamesBundle(treeId, names), ct);

        JsonElement loaded = result.GetProperty("names");
        Assert.Equal(["ana", "luis", "luys", "pedro"], loaded.EnumerateArray().Select(n => n.GetProperty("ref").GetString()));
        Assert.Equal(4, loaded.EnumerateArray().Select(n => n.GetProperty("id").GetGuid()).Distinct().Count());
        Assert.Equal(ana, loaded[0].GetProperty("personId").GetGuid());
        Guid luis = loaded[1].GetProperty("personId").GetGuid();
        Assert.NotEqual(ana, luis);
        Assert.Equal(luis, loaded[2].GetProperty("personId").GetGuid());
        Assert.False(loaded[3].TryGetProperty("personId", out JsonElement pedro) && pedro.ValueKind != JsonValueKind.Null);
        Assert.Empty(result.GetProperty("recordPersons").EnumerateArray());

        JsonElement found = await McpTestClient.CallOkAsync(
            client,
            "find_or_create_person",
            $$$"""{"treeId": "{{{treeId}}}", "externalId": {"system": "familysearch", "value": "T-1"}, "person": {"nameAsWritten": "Other"}}""",
            ct);
        Assert.Equal(luis, found.GetProperty("personId").GetGuid());
        Assert.False(found.GetProperty("created").GetBoolean());

        Assert.Equal(batchesBefore + 1, await testDb.CountAsync("""SELECT count(DISTINCT "BatchId") FROM "AuditEntries" """, ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string other = """[{"ref": "x", "nameAsWritten": "X", "personId": "00000000-0000-0000-0000-000000000001", "person": {"nameAsWritten": "X"}}]""";
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", NamesBundle(treeId, other, entryNumber: "\"2\""), "invalid_name", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", NamesBundle(treeId, """[{"ref": "x"}]""", """ "claims": [{"type": "baptism", "participants": []}] """, "\"3\""), "invalid_bundle", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", NamesBundle(treeId, """[null]""", entryNumber: "\"4\""), "invalid_bundle", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", NamesBundle(treeId, """[{"ref": ""}]""", entryNumber: "\"5\""), "invalid_text", ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", NamesBundle(treeId, """[{"ref": "a"}, {"ref": "a"}]""", entryNumber: "\"6\""), "duplicate_ref", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    private static string EntryBundle(Guid treeId, string entryNumber, string names, string? facts = null, string? relationships = null) =>
        $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register C"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "{{{entryNumber}}}"},
              "names": {{{names}}}{{{(facts is null ? "" : ", \"facts\": " + facts)}}}{{{(relationships is null ? "" : ", \"relationships\": " + relationships)}}}
            }
            """;

    private static async Task<T> InTreeAsync<T>(KapwaApiFactory factory, Guid treeId, Func<KapwaDbContext, Task<T>> read)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        return await read(db);
    }

    [Fact]
    public async Task A_bundle_states_facts_and_relationships_that_each_cite_the_entry()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryBundle(
                treeId,
                "1",
                """[{"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}}, {"ref": "rosa", "nameAsWritten": "Rosa", "person": {"nameAsWritten": "Rosa"}}]""",
                """[{"type": "baptism", "dateAsWritten": "1 de mayo", "participants": [{"name": "ana", "role": "child"}], "quote": "bautizó"}]""",
                """[{"kind": "parent_child", "from": "rosa", "to": "ana", "quote": "hija de"}]"""),
            ct);

        Guid citationId = result.GetProperty("citationId").GetGuid();
        Guid factId = result.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        Guid relationshipId = result.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid();
        Assert.True(result.GetProperty("facts")[0].GetProperty("created").GetBoolean());
        Assert.True(result.GetProperty("relationships")[0].GetProperty("created").GetBoolean());

        await InTreeAsync(factory, treeId, async db =>
        {
            Fact fact = await db.Facts.SingleAsync(ct);
            Assert.Equal(factId, fact.Id);
            Assert.Equal("baptism", fact.Type);
            Assert.Equal("1 de mayo", fact.DateAsWritten);
            Assert.Single(await db.FactParticipants.Where(p => p.FactId == fact.Id).ToListAsync(ct));
            Relationship relationship = await db.Relationships.SingleAsync(ct);
            Assert.Equal(relationshipId, relationship.Id);
            Assert.Equal("parent_child", relationship.Kind);
            Assert.Equal("birth", relationship.RelationshipType);
            Assert.Equal("proven", relationship.Status);

            List<CitationLink> links = await db.CitationLinks.OrderBy(l => l.Id).ToListAsync(ct);
            Assert.Equal(2, links.Count);
            Assert.All(links, l => Assert.Equal(citationId, l.CitationId));
            Assert.All(links, l => Assert.True(l.CreatedTarget));
            Assert.Equal("bautizó", links.Single(l => l.FactId == factId).Quote);
            Assert.Equal("hija de", links.Single(l => l.RelationshipId == relationshipId).Quote);
            return 0;
        });
    }

    [Fact]
    public async Task A_fact_that_points_at_an_existing_one_adds_a_citation_and_fills_only_its_blanks()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid birth = (await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "date": "abt 1891", "participants": [{"personId": "{{{ana}}}", "role": "child", "principal": true}]}}""",
            ct)).GetProperty("id").GetGuid();

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryBundle(
                treeId,
                "1",
                $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}]""",
                $$$"""
                [
                  {"ref": "b", "factId": "{{{birth}}}", "date": "1890", "dateAsWritten": "1890", "placeAsWritten": "Loon"},
                  {"sameAs": "b", "value": "x"}
                ]
                """),
            ct);

        Assert.Equal([birth, birth], result.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("factId").GetGuid()));
        Assert.All(result.GetProperty("facts").EnumerateArray(), f => Assert.False(f.GetProperty("created").GetBoolean()));
        await InTreeAsync(factory, treeId, async db =>
        {
            Fact fact = await db.Facts.SingleAsync(ct);
            Assert.Equal("abt 1891", fact.Date);
            Assert.Null(fact.DateAsWritten);
            Assert.Equal("Loon", fact.PlaceAsWritten);
            Assert.Equal("x", fact.Value);
            List<CitationLink> links = await db.CitationLinks.ToListAsync(ct);
            Assert.Equal(2, links.Count);
            Assert.All(links, l => Assert.Equal(birth, l.FactId));
            Assert.All(links, l => Assert.False(l.CreatedTarget));
            return 0;
        });
    }

    [Fact]
    public async Task Two_entries_that_state_one_relationship_cite_one_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid rosa = await McpTestClient.CreatePersonAsync(client, treeId, "Rosa", ct);
        string names = $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}, {"ref": "rosa", "personId": "{{{rosa}}}"}]""";

        JsonElement first = await McpTestClient.CallOkAsync(
            client, "add_source_bundle", EntryBundle(treeId, "1", names, relationships: """[{"kind": "parent_child", "from": "rosa", "to": "ana"}]"""), ct);
        JsonElement second = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryBundle(treeId, "2", names, relationships: """[{"kind": "parent_child", "from": "rosa", "to": "ana"}, {"kind": "parent_child", "from": "ana", "to": "rosa"}]"""),
            ct);

        Guid shared = first.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid();
        Assert.True(first.GetProperty("relationships")[0].GetProperty("created").GetBoolean());
        Assert.Equal(shared, second.GetProperty("relationships")[0].GetProperty("relationshipId").GetGuid());
        Assert.False(second.GetProperty("relationships")[0].GetProperty("created").GetBoolean());
        Guid reverse = second.GetProperty("relationships")[1].GetProperty("relationshipId").GetGuid();
        Assert.NotEqual(shared, reverse);
        Assert.True(second.GetProperty("relationships")[1].GetProperty("created").GetBoolean());

        await InTreeAsync(factory, treeId, async db =>
        {
            Assert.Equal(2, await db.Relationships.CountAsync(ct));
            Relationship row = await db.Relationships.SingleAsync(r => r.Id == shared, ct);
            Assert.Equal(rosa, row.FromPersonId);
            Assert.Equal(ana, row.ToPersonId);
            Assert.Equal(2, await db.CitationLinks.CountAsync(l => l.RelationshipId == shared, ct));
            Assert.Equal(1, await db.CitationLinks.CountAsync(l => l.RelationshipId == reverse, ct));
            return 0;
        });
    }

    [Fact]
    public async Task A_marriage_needs_two_different_spouses_and_every_other_fact_one_person()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid ana = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        Guid luis = await McpTestClient.CreatePersonAsync(client, treeId, "Luis", ct);
        string names = $$$"""[{"ref": "ana", "personId": "{{{ana}}}"}, {"ref": "ana2", "personId": "{{{ana}}}"}, {"ref": "luis", "personId": "{{{luis}}}"}, {"ref": "nobody"}]""";
        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        async Task RefusedAsync(string facts, string code, string entry)
        {
            await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", EntryBundle(treeId, entry, names, facts), code, ct);
            Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        }

        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}]}]""", "invalid_participants", "1");
        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "ana2", "role": "spouse"}]}]""", "invalid_participants", "2");
        await RefusedAsync("""[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "luis", "role": "child"}]}]""", "invalid_participants", "3");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ana", "role": "child"}, {"name": "luis", "role": "child"}]}]""", "invalid_participants", "4");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "nobody", "role": "child"}]}]""", "participant_not_linked", "5");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ghost", "role": "child"}]}]""", "unknown_ref", "6");
        await RefusedAsync($$$"""[{"type": "baptism", "factId": "{{{Guid.NewGuid()}}}", "participants": [{"name": "ana", "role": "child"}]}]""", "invalid_fact", "7");
        await RefusedAsync("""[{"type": "baptism"}]""", "invalid_participants", "8");
        await RefusedAsync("""[{"value": "x"}]""", "invalid_fact", "9");
        await RefusedAsync($$$"""[{"ref": "b", "type": "baptism", "participants": [{"name": "ana", "role": "child"}]}, {"factId": "{{{Guid.NewGuid()}}}", "sameAs": "b"}]""", "invalid_fact", "10");
        await RefusedAsync($$$"""[{"factId": "{{{Guid.NewGuid()}}}"}]""", "record_not_found", "11");
        await RefusedAsync("""[{"sameAs": "later"}, {"ref": "later", "type": "baptism", "participants": [{"name": "ana", "role": "child"}]}]""", "unknown_ref", "12");
        await RefusedAsync("""[null]""", "invalid_bundle", "13");
        await RefusedAsync("""[{"type": "baptism", "participants": [null]}]""", "invalid_participants", "14");
        await RefusedAsync("""[{"ref": "", "type": "baptism", "participants": [{"name": "ana", "role": "child"}]}]""", "invalid_text", "15");
        await RefusedAsync("""[{"ref": "b", "type": "baptism", "participants": [{"name": "ana", "role": "child"}]}, {"ref": "b", "type": "baptism", "participants": [{"name": "luis", "role": "child"}]}]""", "duplicate_ref", "16");
        await RefusedAsync("""[{"type": "wedding", "participants": [{"name": "ana", "role": "child"}]}]""", "unknown_type", "17");
        await RefusedAsync("""[{"type": "baptism", "participants": [{"name": "ana", "role": "mayor"}]}]""", "unknown_role", "18");

        JsonElement marriage = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryBundle(treeId, "19", names, """[{"type": "marriage", "participants": [{"name": "ana", "role": "spouse"}, {"name": "luis", "role": "spouse"}]}]"""),
            ct);
        Guid factId = marriage.GetProperty("facts")[0].GetProperty("factId").GetGuid();
        await InTreeAsync(factory, treeId, async db =>
        {
            List<FactParticipant> participants = await db.FactParticipants.Where(p => p.FactId == factId).ToListAsync(ct);
            Assert.Equal([ana, luis], participants.Select(p => p.PersonId).Order());
            Assert.All(participants, p => Assert.Equal("spouse", p.Role));
            return 0;
        });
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
        Assert.StartsWith("forbidden_scope", McpTestClient.Text(refused));
    }
}