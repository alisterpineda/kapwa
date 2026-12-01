using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public class McpBundleReloadTests(PostgresFixture postgres)
{
    private static readonly string[] RecordTables =
    [
        "Sources", "Citations", "RecordPersons", "Claims", "ClaimParticipants", "ExternalIds", "Repositories", "AuditEntries", "IdentityLinks", "IdempotencyRecords",
    ];

    private sealed record Bundle(
        Guid TreeId,
        string? SourceTitle = "Register R",
        Guid? SourceId = null,
        string? ExternalId = "1:1:TEST-1",
        string? Film = null,
        string? ImageNumber = null,
        string? EntryNumber = null,
        string Folio = "3",
        string SecondName = "Luis",
        bool ThirdRecordPerson = false,
        string FirstClaimValue = "first",
        bool SecondClaim = true,
        string? Key = null)
    {
        public string Json()
        {
            JsonObject citation = new() { ["folio"] = Folio };
            if (ExternalId is not null)
            {
                citation["externalId"] = new JsonObject { ["system"] = "familysearch", ["value"] = ExternalId };
            }

            if (Film is not null)
            {
                citation["film"] = Film;
            }

            if (ImageNumber is not null)
            {
                citation["imageNumber"] = ImageNumber;
            }

            if (EntryNumber is not null)
            {
                citation["entryNumber"] = EntryNumber;
            }

            JsonArray recordPersons =
            [
                new JsonObject { ["ref"] = "a", ["nameAsWritten"] = "Ana" },
                new JsonObject { ["ref"] = "b", ["nameAsWritten"] = SecondName },
            ];
            if (ThirdRecordPerson)
            {
                recordPersons.Add(new JsonObject { ["ref"] = "c", ["nameAsWritten"] = "Pedro" });
            }

            JsonArray claims =
            [
                new JsonObject
                {
                    ["type"] = "baptism",
                    ["value"] = FirstClaimValue,
                    ["participants"] = new JsonArray(new JsonObject { ["recordPerson"] = "a", ["role"] = "child", ["principal"] = true }),
                },
            ];
            if (SecondClaim)
            {
                claims.Add(new JsonObject
                {
                    ["type"] = "birth",
                    ["participants"] = new JsonArray(new JsonObject { ["recordPerson"] = "b", ["role"] = "child", ["principal"] = true }),
                });
            }

            JsonObject root = new()
            {
                ["treeId"] = TreeId.ToString(),
                ["citation"] = citation,
                ["recordPersons"] = recordPersons,
                ["claims"] = claims,
            };
            if (SourceId is { } sourceId)
            {
                root["sourceId"] = sourceId.ToString();
            }
            else if (SourceTitle is not null)
            {
                root["source"] = new JsonObject { ["title"] = SourceTitle };
            }

            if (Key is not null)
            {
                root["idempotencyKey"] = Key;
            }

            return root.ToJsonString();
        }
    }

    private static Guid? BatchIdOf(JsonElement result) =>
        result.TryGetProperty("batchId", out JsonElement batchId) && batchId.ValueKind != JsonValueKind.Null ? batchId.GetGuid() : null;

    private static Guid? PersonIdOf(JsonElement result, int index) =>
        result.GetProperty("recordPersons")[index].TryGetProperty("personId", out JsonElement personId) && personId.ValueKind != JsonValueKind.Null
            ? personId.GetGuid()
            : null;

    private static async Task<long[]> CountsAsync(TestDb testDb, CancellationToken ct)
    {
        List<long> counts = [];
        foreach (string table in RecordTables)
        {
            counts.Add(await testDb.CountAsync($"""SELECT count(*) FROM "{table}" """, ct));
        }

        return [.. counts];
    }

    [Fact]
    public async Task Loading_a_bundle_again_writes_nothing_and_a_changed_bundle_updates_only_what_changed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        Bundle bundle = new(treeId);
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", bundle.Json(), ct);
        Assert.True(first.GetProperty("created").GetBoolean());
        Assert.NotNull(BatchIdOf(first));
        Guid sourceId = first.GetProperty("sourceId").GetGuid();
        Guid citationId = first.GetProperty("citationId").GetGuid();
        List<Guid> recordPersonIds = first.GetProperty("recordPersons").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
        List<Guid> claimIds = first.GetProperty("claimIds").EnumerateArray().Select(e => e.GetGuid()).ToList();
        long[] counts = await CountsAsync(testDb, ct);

        JsonElement again = await McpTestClient.CallOkAsync(client, "add_source_bundle", bundle.Json(), ct);
        Assert.False(again.GetProperty("created").GetBoolean());
        Assert.Null(BatchIdOf(again));
        Assert.Equal(sourceId, again.GetProperty("sourceId").GetGuid());
        Assert.Equal(citationId, again.GetProperty("citationId").GetGuid());
        Assert.Equal(recordPersonIds, again.GetProperty("recordPersons").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()));
        Assert.Equal(claimIds, again.GetProperty("claimIds").EnumerateArray().Select(e => e.GetGuid()));
        Assert.Equal(counts, await CountsAsync(testDb, ct));

        JsonElement other = await McpTestClient.CallOkAsync(
            client, "add_source_bundle", new Bundle(treeId, SourceTitle: "Register Two", ExternalId: "1:1:TEST-OTHER").Json(), ct);
        Guid otherSourceId = other.GetProperty("sourceId").GetGuid();
        counts = await CountsAsync(testDb, ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", new Bundle(treeId, SourceTitle: null, SourceId: otherSourceId).Json(), "citation_exists", ct);
        Assert.Equal(counts, await CountsAsync(testDb, ct));

        Guid personId = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        await McpTestClient.LinkAsync(client, treeId, recordPersonIds[0], personId, ct);
        counts = await CountsAsync(testDb, ct);
        JsonElement linked = await McpTestClient.CallOkAsync(client, "add_source_bundle", bundle.Json(), ct);
        Assert.Null(BatchIdOf(linked));
        Assert.Equal(personId, PersonIdOf(linked, 0));
        Assert.Null(PersonIdOf(linked, 1));
        Assert.Equal(counts, await CountsAsync(testDb, ct));

        Bundle keyed = new(treeId, SourceTitle: "Register Three", ExternalId: "1:1:TEST-4", Key: "reload-key-1");
        JsonElement keyedFirst = await McpTestClient.CallOkAsync(client, "add_source_bundle", keyed.Json(), ct);
        Assert.True(keyedFirst.GetProperty("created").GetBoolean());
        Assert.Null(PersonIdOf(keyedFirst, 0));
        Guid keyedPerson = await McpTestClient.CreatePersonAsync(client, treeId, "Ana", ct);
        await McpTestClient.LinkAsync(client, treeId, keyedFirst.GetProperty("recordPersons")[0].GetProperty("id").GetGuid(), keyedPerson, ct);
        JsonElement replay = await McpTestClient.CallOkAsync(client, "add_source_bundle", keyed.Json(), ct);
        Assert.Equal(BatchIdOf(keyedFirst), BatchIdOf(replay));
        Assert.True(replay.GetProperty("created").GetBoolean());
        Assert.Equal(keyedPerson, PersonIdOf(replay, 0));
        Assert.Equal(keyedFirst.GetProperty("citationId").GetGuid(), replay.GetProperty("citationId").GetGuid());

        JsonElement changed = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            (bundle with { Folio = "4", SecondName = "Luisa", ThirdRecordPerson = true, FirstClaimValue = "changed", SecondClaim = false }).Json(),
            ct);
        Assert.False(changed.GetProperty("created").GetBoolean());
        Guid changedBatch = BatchIdOf(changed)!.Value;
        Assert.Equal(citationId, changed.GetProperty("citationId").GetGuid());
        Assert.Equal(3, changed.GetProperty("recordPersons").GetArrayLength());
        Assert.Single(changed.GetProperty("claimIds").EnumerateArray());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        List<AuditEntry> audit = await db.AuditEntries.Where(a => a.BatchId == changedBatch).ToListAsync(ct);
        List<AuditEntry> updates = audit.Where(a => a.OperationType == AuditOperationType.Update).ToList();
        Assert.Equal(["citation", "claim", "record_person"], updates.Select(a => a.RecordType).Order());
        Assert.All(updates, a => Assert.Equal(2, a.VersionAfter));
        AuditEntry created = Assert.Single(audit, a => a.OperationType == AuditOperationType.Create);
        Assert.Equal("record_person", created.RecordType);
        Assert.Equal(4, audit.Count);

        RecordPerson added = await db.RecordPersons.SingleAsync(r => r.Id == created.RecordId, ct);
        Assert.Equal(2, added.Position);
        Assert.Equal(2, await db.Claims.CountAsync(c => c.CitationId == citationId, ct));
        Assert.Equal(claimIds[1], (await db.Claims.SingleAsync(c => c.Id == claimIds[1], ct)).Id);

        long raised = 0;
        foreach (string table in new[] { "Sources", "Citations", "RecordPersons", "Claims", "ClaimParticipants" })
        {
            raised += await testDb.CountAsync($"""SELECT count(*) FROM "{table}" WHERE "Version" > 1""", ct);
        }

        Assert.Equal(3, raised);
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Citations" WHERE "Version" = 2""", ct));
    }

    [Fact]
    public async Task A_bundle_without_an_external_id_matches_on_source_title_and_locators()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        Bundle located = new(treeId, ExternalId: null, Film: "F", ImageNumber: "7", EntryNumber: "12");
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", located.Json(), ct);
        Assert.True(first.GetProperty("created").GetBoolean());
        JsonElement second = await McpTestClient.CallOkAsync(client, "add_source_bundle", located.Json(), ct);
        Assert.False(second.GetProperty("created").GetBoolean());
        Assert.Null(BatchIdOf(second));
        Assert.Equal(first.GetProperty("citationId").GetGuid(), second.GetProperty("citationId").GetGuid());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));

        JsonElement elsewhere = await McpTestClient.CallOkAsync(client, "add_source_bundle", (located with { SourceTitle = "Register Other" }).Json(), ct);
        Assert.True(elsewhere.GetProperty("created").GetBoolean());
        Assert.NotEqual(first.GetProperty("sourceId").GetGuid(), elsewhere.GetProperty("sourceId").GetGuid());
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Sources" """, ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));

        JsonElement identified = await McpTestClient.CallOkAsync(client, "add_source_bundle", (located with { ExternalId = "1:1:TEST-9" }).Json(), ct);
        Assert.False(identified.GetProperty("created").GetBoolean());
        Guid citationId = first.GetProperty("citationId").GetGuid();
        Assert.Equal(citationId, identified.GetProperty("citationId").GetGuid());
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "ExternalIds" """, ct));
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "ExternalIds" WHERE "RecordType" = 'citation' AND "RecordId" = '{citationId}' AND "Value" = '1:1:TEST-9' """, ct));

        Guid sourceId = first.GetProperty("sourceId").GetGuid();
        JsonElement second2 = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(treeId, SourceTitle: null, SourceId: sourceId, ExternalId: "1:1:TEST-2").Json(), ct);
        JsonElement third = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(treeId, SourceTitle: null, SourceId: sourceId, ExternalId: "1:1:TEST-3").Json(), ct);
        Assert.True(second2.GetProperty("created").GetBoolean());
        Assert.True(third.GetProperty("created").GetBoolean());
        Assert.NotEqual(second2.GetProperty("citationId").GetGuid(), third.GetProperty("citationId").GetGuid());
        Assert.Equal(4, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));

        long[] counts = await CountsAsync(testDb, ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", new Bundle(treeId, SourceTitle: null, SourceId: sourceId, ExternalId: null).Json(), "natural_key_required", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", new Bundle(treeId, SourceTitle: null, SourceId: sourceId, ExternalId: null, Film: "F", ImageNumber: "9").Json(), "natural_key_required", ct);
        Assert.Equal(counts, await CountsAsync(testDb, ct));
    }

    [Fact]
    public async Task A_bundle_whose_locators_match_a_citation_with_another_external_id_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        Bundle entry = new(treeId, ExternalId: "1:1:TEST-A", Film: "F", ImageNumber: "7", EntryNumber: "12");
        await McpTestClient.CallOkAsync(client, "add_source_bundle", entry.Json(), ct);

        long[] counts = await CountsAsync(testDb, ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", (entry with { ExternalId = "1:1:TEST-B", FirstClaimValue = "other" }).Json(), "citation_exists", ct);
        Assert.Equal(counts, await CountsAsync(testDb, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Claims" WHERE "Value" = 'first' """, ct));
    }

    [Fact]
    public async Task A_bundle_finds_its_citation_under_any_source_that_shares_the_title()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        // Two sources with one title, as a tree loaded before sources were matched by title can hold, each with its own entry.
        Bundle earlier = new(treeId, ExternalId: null, Film: "F", ImageNumber: "7", EntryNumber: "12");
        Bundle later = new(treeId, SourceTitle: "Register Later", ExternalId: "1:1:TEST-L", Film: "F", ImageNumber: "8", EntryNumber: "13");
        await McpTestClient.CallOkAsync(client, "add_source_bundle", earlier.Json(), ct);
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", later.Json(), ct);
        Assert.Equal(1, await testDb.CountAsync(
            """WITH renamed AS (UPDATE "Sources" SET "Title" = 'Register R' WHERE "Title" = 'Register Later' RETURNING 1) SELECT count(*) FROM renamed""", ct));

        long[] counts = await CountsAsync(testDb, ct);
        JsonElement byLocators = await McpTestClient.CallOkAsync(client, "add_source_bundle", (later with { SourceTitle = "Register R", ExternalId = null }).Json(), ct);
        JsonElement byExternalId = await McpTestClient.CallOkAsync(client, "add_source_bundle", (later with { SourceTitle = "Register R" }).Json(), ct);

        foreach (JsonElement again in new[] { byLocators, byExternalId })
        {
            Assert.False(again.GetProperty("created").GetBoolean());
            Assert.Null(BatchIdOf(again));
            Assert.Equal(first.GetProperty("citationId").GetGuid(), again.GetProperty("citationId").GetGuid());
            Assert.Equal(first.GetProperty("sourceId").GetGuid(), again.GetProperty("sourceId").GetGuid());
        }

        Assert.Equal(counts, await CountsAsync(testDb, ct));
    }

    [Fact]
    public async Task A_keyed_bundle_that_creates_a_repository_replays_when_retried()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        JsonObject call = JsonNode.Parse(new Bundle(treeId, Key: "repository-key").Json())!.AsObject();
        call["source"]!["repositoryName"] = "Diocesan archive";
        string json = call.ToJsonString();

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", json, ct);
        JsonElement retry = await McpTestClient.CallOkAsync(client, "add_source_bundle", json, ct);

        Assert.Equal(BatchIdOf(first), BatchIdOf(retry));
        Assert.True(retry.GetProperty("created").GetBoolean());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
    }
}