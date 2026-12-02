using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core;
using Kapwa.Core.Evidence;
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
    public async Task Notes_on_a_source_and_a_citation_are_stored_and_a_changed_note_updates_only_that_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        string Load(string citationNotes)
        {
            JsonObject root = JsonNode.Parse(new Bundle(treeId).Json())!.AsObject();
            root["source"]!["notes"] = "Parish: A";
            root["citation"]!["notes"] = citationNotes;
            return root.ToJsonString();
        }

        async Task<JsonElement> ReadCitationAsync(Guid citationId)
        {
            HttpResponseMessage response = await web.GetAsync($"/api/trees/{treeId}/citations/{citationId}", ct);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load("Fee: 1"), ct);
        Guid citationId = first.GetProperty("citationId").GetGuid();
        JsonElement body = await ReadCitationAsync(citationId);
        Assert.Equal("Fee: 1", body.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("Parish: A", body.GetProperty("source").GetProperty("untrusted").GetProperty("notes").GetString());

        JsonElement again = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load("Fee: 1"), ct);
        Assert.Null(BatchIdOf(again));

        JsonElement changed = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load("Fee: 2"), ct);
        Guid batchId = BatchIdOf(changed)!.Value;
        body = await ReadCitationAsync(citationId);
        Assert.Equal(2, body.GetProperty("version").GetInt32());
        Assert.Equal("Fee: 2", body.GetProperty("untrusted").GetProperty("notes").GetString());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        AuditEntry audit = Assert.Single(await db.AuditEntries.Where(a => a.BatchId == batchId).ToListAsync(ct));
        Assert.Equal("citation", audit.RecordType);
        Assert.Equal(citationId, audit.RecordId);
        Assert.Equal("Fee: 1", System.Text.Json.JsonDocument.Parse(audit.Before!).RootElement.GetProperty("notes").GetString());
        Assert.Equal("Fee: 2", System.Text.Json.JsonDocument.Parse(audit.After!).RootElement.GetProperty("notes").GetString());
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

    // What a re-load does when one value of the bundle differs, keyed by the record and property that holds the value.
    // A property with no entry here must be listed in NotCompared with the reason.
    private static readonly Dictionary<string, Action<JsonObject, Guid>> Changes = new()
    {
        ["NewSource.TemplateKey"] = (b, _) => b["source"]!.AsObject().Remove("templateKey"),
        ["NewSource.Fields"] = (b, _) => b["source"]!["fields"] = new JsonObject { ["parish"] = "Maribojoc" },
        ["NewSource.Notes"] = (b, _) => b["source"]!["notes"] = "Parish: B",
        ["NewSource.RepositoryName"] = (b, _) => b["source"]!["repositoryName"] = "Another archive",
        ["NewSource.DerivedFromSourceId"] = (b, other) => b["source"]!["derivedFromSourceId"] = other.ToString(),
        ["NewCitation.Book"] = (b, _) => b["citation"]!["book"] = "2",
        ["NewCitation.Folio"] = (b, _) => b["citation"]!["folio"] = "2",
        ["NewCitation.FolioSide"] = (b, _) => b["citation"]!["folioSide"] = "verso",
        ["NewCitation.EntryNumber"] = (b, _) => b["citation"]!["entryNumber"] = "2",
        ["NewCitation.Film"] = (b, _) => b["citation"]!["film"] = "G",
        ["NewCitation.ImageNumber"] = (b, _) => b["citation"]!["imageNumber"] = "2",
        ["NewCitation.Url"] = (b, _) => b["citation"]!["url"] = "https://example.org/2",
        ["NewCitation.AccessDate"] = (b, _) => b["citation"]!["accessDate"] = "2026-12-02",
        ["NewCitation.TemplateKey"] = (b, _) => b["citation"]!["templateKey"] = "marriage_entry",
        ["NewCitation.Notes"] = (b, _) => b["citation"]!["notes"] = "Fee: 2",
        ["NewCitation.Fields"] = (b, _) => b["citation"]!["fields"] = new JsonObject { ["feeCura"] = "P 1" },
        ["NewRecordPerson.NameAsWritten"] = (b, _) => b["recordPersons"]![0]!["nameAsWritten"] = "Anna",
        ["NewClaim.Type"] = (b, _) => b["claims"]![0]!["type"] = "birth",
        ["NewClaim.Value"] = (b, _) => b["claims"]![0]!["value"] = "2",
        ["NewClaim.DateAsWritten"] = (b, _) => b["claims"]![0]!["dateAsWritten"] = "en 1918",
        ["NewClaim.PlaceAsWritten"] = (b, _) => b["claims"]![0]!["placeAsWritten"] = "otra iglesia",
        ["NewClaim.Informant"] = (b, _) => b["claims"]![0]!["informant"] = "otro",
        ["NewClaim.Quality"] = (b, _) => b["claims"]![0]!["quality"] = "secondary",
        ["NewClaim.Date"] = (b, _) => b["claims"]![0]!["date"] = "1918",
        ["NewClaimParticipant.RecordPerson"] = (b, _) => b["claims"]![0]!["participants"]![1]!["recordPerson"] = "c",
        ["NewClaimParticipant.Role"] = (b, _) => b["claims"]![0]!["participants"]![1]!["role"] = "officiant",
        ["NewClaimParticipant.RoleAsWritten"] = (b, _) => b["claims"]![0]!["participants"]![1]!["roleAsWritten"] = "testigo",
        ["NewClaimParticipant.Principal"] = (b, _) =>
        {
            b["claims"]![0]!["participants"]![0]!["principal"] = false;
            b["claims"]![0]!["participants"]![1]!["principal"] = true;
        },
    };

    private static readonly Dictionary<string, string> NotCompared = new()
    {
        ["NewSource.Title"] = "finds the source, so another title is another source",
        ["NewCitation.ExternalId"] = "finds the citation, so another value is another citation",
        ["NewRecordPerson.Ref"] = "names a record-person within the bundle and is not stored",
        ["NewClaim.Participants"] = "compared through the properties of each participant",
    };

    [Fact]
    public async Task Changing_any_one_value_of_a_loaded_bundle_makes_the_next_load_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);

        // A value the bundle can carry and this test does not change would let a re-load that ignores it pass unseen.
        Type[] records = [typeof(NewSource), typeof(NewCitation), typeof(NewRecordPerson), typeof(NewClaim), typeof(NewClaimParticipant)];
        IEnumerable<string> carried = records.SelectMany(r => r.GetProperties().Select(p => $"{r.Name}.{p.Name}"));
        Assert.Equal(carried.Order(StringComparer.Ordinal), Changes.Keys.Concat(NotCompared.Keys).Order(StringComparer.Ordinal));

        JsonElement other = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(treeId, SourceTitle: "Register O", ExternalId: "1:1:OTHER").Json(), ct);
        Guid otherSourceId = other.GetProperty("sourceId").GetGuid();

        string original = $$$"""
            {
              "treeId": "{{{treeId}}}",
              "source": {"title": "Register R", "templateKey": "parish_register", "repositoryName": "Diocesan archive"},
              "citation": {"book": "1", "folio": "1", "folioSide": "recto", "entryNumber": "1", "film": "F", "imageNumber": "1",
                "url": "https://example.org/1", "accessDate": "2026-12-01", "templateKey": "baptism_entry",
                "externalId": {"system": "familysearch", "value": "1:1:TEST-1"}},
              "recordPersons": [{"ref": "a", "nameAsWritten": "Ana"}, {"ref": "b", "nameAsWritten": "Luis"}, {"ref": "c", "nameAsWritten": "Pedro"}],
              "claims": [{"type": "baptism", "value": "1", "dateAsWritten": "en 1917", "placeAsWritten": "esta iglesia", "informant": "el cura",
                "quality": "primary", "date": "1917", "participants": [
                  {"recordPerson": "a", "role": "child", "roleAsWritten": "hija", "principal": true},
                  {"recordPerson": "b", "role": "witness", "roleAsWritten": "padrino"}]}]
            }
            """;
        await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct);
        Assert.Null(BatchIdOf(await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct)));

        foreach ((string property, Action<JsonObject, Guid> change) in Changes)
        {
            JsonObject changed = JsonNode.Parse(original)!.AsObject();
            change(changed, otherSourceId);
            JsonElement result = await McpTestClient.CallOkAsync(client, "add_source_bundle", changed.ToJsonString(), ct);
            Assert.True(BatchIdOf(result) is not null, $"A changed {property} was not written.");
            Assert.False(result.GetProperty("created").GetBoolean());

            // Back to the original, so the next change is the only difference.
            Assert.True(BatchIdOf(await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct)) is not null, $"Restoring {property} was not written.");
        }
    }

    // An entry of the new shape: three names (a new person, a person found by FamilySearch ID, nobody), a baptism fact, a fact that
    // points at an existing birth, and a parent-child relationship.
    private static string EntryJson(Guid treeId, Guid birth, Action<JsonObject>? edit = null)
    {
        JsonObject root = JsonNode.Parse($$$$"""
            {
              "treeId": "{{{{treeId}}}}",
              "source": {"title": "Register N"},
              "citation": {"film": "F", "imageNumber": "1", "entryNumber": "1"},
              "names": [
                {"ref": "ana", "nameAsWritten": "Ana", "person": {"nameAsWritten": "Ana"}},
                {"ref": "luis", "nameAsWritten": "Luis", "description": "padrino", "person": {"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "T-2"}}},
                {"ref": "pedro", "nameAsWritten": "Pedro"}
              ],
              "facts": [
                {"type": "baptism", "date": "1917", "participants": [{"name": "ana", "role": "child"}], "quote": "bautizo"},
                {"factId": "{{{{birth}}}}", "date": "1890", "placeAsWritten": "Loon", "quote": "nacio"}
              ],
              "relationships": [{"kind": "parent_child", "from": "luis", "to": "ana", "quote": "hijo de"}]
            }
            """)!.AsObject();
        edit?.Invoke(root);
        return root.ToJsonString();
    }

    private static async Task<Guid> CreateBirthAsync(McpClient client, Guid treeId, CancellationToken ct)
    {
        Guid zeta = await McpTestClient.CreatePersonAsync(client, treeId, "Zeta", ct);
        JsonElement birth = await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"treeId": "{{{treeId}}}", "kind": "fact", "fact": {"type": "birth", "date": "abt 1891", "participants": [{"personId": "{{{zeta}}}", "role": "child", "principal": true}]}}""",
            ct);
        return birth.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Loading_an_entry_again_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid birth = await CreateBirthAsync(client, treeId, ct);

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);
        Assert.NotNull(BatchIdOf(first));
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement second = await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);

        Assert.Null(BatchIdOf(second));
        Assert.False(second.GetProperty("created").GetBoolean());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), second.GetProperty("citationId").GetGuid());
        Assert.Equal(first.GetProperty("names").GetRawText(), second.GetProperty("names").GetRawText());
        Assert.Equal(first.GetProperty("facts").GetRawText(), second.GetProperty("facts").GetRawText());
        Assert.Equal(first.GetProperty("relationships").GetRawText(), second.GetProperty("relationships").GetRawText());
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    [Fact]
    public async Task A_changed_entry_updates_only_the_rows_that_changed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid birth = await CreateBirthAsync(client, treeId, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root =>
            {
                root["names"]![1]!["description"] = "padrino de pila";
                root["facts"]![0]!["date"] = "1918";
                root["relationships"]![0]!["quote"] = "hijo legitimo de";
            }),
            ct);

        Guid batchId = BatchIdOf(result)!.Value;
        Assert.Equal(3, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id""", ct, ("id", batchId)));
        Assert.Equal(
            3,
            await testDb.CountAsync(
                """SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Update' AND "VersionAfter" = 2 AND "RecordType" IN ('entry_name', 'fact', 'citation_link')""",
                ct,
                ("id", batchId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "EntryNames" WHERE "Version" = 2 AND "Description" = 'padrino de pila'""", ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "EntryNames" WHERE "Version" = 1""", ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Type" = 'baptism' AND "Version" = 2 AND "Date" = '1918'""", ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "Version" = 2 AND "Quote" = 'hijo legitimo de'""", ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "CitationLinks" WHERE "Version" = 1""", ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Relationships" WHERE "Version" = 1""", ct));
    }

    [Fact]
    public async Task A_reload_never_rewrites_a_fact_it_only_cites()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid birth = await CreateBirthAsync(client, treeId, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        long version = await testDb.CountAsync("""SELECT "Version"::bigint FROM "Facts" WHERE "Type" = 'birth' """, ct);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root =>
            {
                root["facts"]![1]!["date"] = "1889";
                root["facts"]![1]!["placeAsWritten"] = "Elsewhere";
            }),
            ct);

        Assert.Null(BatchIdOf(result));
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Type" = 'birth' AND "Date" = 'abt 1891' AND "PlaceAsWritten" = 'Loon' """, ct));
        Assert.Equal(version, await testDb.CountAsync("""SELECT "Version"::bigint FROM "Facts" WHERE "Type" = 'birth' """, ct));
    }

    [Fact]
    public async Task A_reload_adds_what_is_new_and_links_a_name_that_was_unlinked()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid birth = await CreateBirthAsync(client, treeId, ct);
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, treeId, "Pedro", ct);
        Guid luis = first.GetProperty("names")[1].GetProperty("personId").GetGuid();

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root =>
            {
                root["names"]![2]!["personId"] = pedro.ToString();

                // A person the bundle gives for a name that is already linked is ignored.
                root["names"]![1]!["person"] = null;
                root["names"]![1]!["personId"] = pedro.ToString();
                root["names"]!.AsArray().Add(JsonNode.Parse("""{"ref": "maria", "nameAsWritten": "Maria"}"""));
            }),
            ct);

        Guid batchId = BatchIdOf(result)!.Value;
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id""", ct, ("id", batchId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Link' AND "RecordType" = 'entry_name' AND "VersionAfter" = 2""", ct, ("id", batchId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Create' AND "RecordType" = 'entry_name' """, ct, ("id", batchId)));
        JsonElement names = result.GetProperty("names");
        Assert.Equal(4, names.GetArrayLength());
        Assert.Equal(luis, names[1].GetProperty("personId").GetGuid());
        Assert.Equal(pedro, names[2].GetProperty("personId").GetGuid());
        Assert.False(names[3].TryGetProperty("personId", out JsonElement maria) && maria.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task A_reload_whose_fact_at_a_position_is_a_different_fact_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid treeId = await McpTestClient.CreateTreeAsync(client, ct);
        Guid birth = await CreateBirthAsync(client, treeId, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", EntryJson(treeId, birth), ct);
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root => root["facts"]!.AsArray().Insert(
                0, JsonNode.Parse("""{"type": "residence", "participants": [{"name": "ana", "role": "subject"}]}"""))),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root => root["facts"]![0]!["participants"]![0]!["name"] = "luis"),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root => root["facts"]![1]!["factId"] = Guid.NewGuid().ToString()),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            EntryJson(treeId, birth, root =>
            {
                root["relationships"]![0]!["from"] = "ana";
                root["relationships"]![0]!["to"] = "luis";
            }),
            "relationship_mismatch",
            ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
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