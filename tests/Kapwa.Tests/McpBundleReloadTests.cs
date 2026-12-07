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
        "Sources", "Citations", "CitationNames", "Facts", "FactParticipants", "Relationships", "CitationLinks", "ExternalIds", "Repositories", "AuditEntries", "IdempotencyRecords",
    ];

    private sealed record Bundle(
        string? SourceTitle = "Register R",
        Guid? SourceId = null,
        string? ExternalId = "1:1:TEST-1",
        string? Film = null,
        string? ImageNumber = null,
        string? EntryNumber = null,
        string Folio = "3",
        string SecondName = "Luis",
        bool ThirdName = false,
        string FirstFactValue = "first",
        bool SecondFact = true,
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

            JsonArray names =
            [
                new JsonObject { ["ref"] = "a", ["nameAsWritten"] = "Ana", ["person"] = new JsonObject { ["nameAsWritten"] = "Ana" } },
                new JsonObject { ["ref"] = "b", ["nameAsWritten"] = SecondName, ["person"] = new JsonObject { ["nameAsWritten"] = "Luis" } },
            ];
            if (ThirdName)
            {
                names.Add(new JsonObject { ["ref"] = "c", ["nameAsWritten"] = "Pedro" });
            }

            JsonArray facts =
            [
                new JsonObject
                {
                    ["type"] = "death",
                    ["value"] = FirstFactValue,
                    ["participants"] = new JsonArray(new JsonObject { ["name"] = "a", ["role"] = "subject" }),
                },
            ];
            if (SecondFact)
            {
                facts.Add(new JsonObject
                {
                    ["type"] = "birth",
                    ["participants"] = new JsonArray(new JsonObject { ["name"] = "b", ["role"] = "child" }),
                });
            }

            JsonObject root = new()
            {
                ["citation"] = citation,
                ["names"] = names,
                ["facts"] = facts,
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
    public async Task Notes_on_a_source_and_a_citation_are_stored_and_a_changed_note_updates_only_that_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User owner, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, owner.Id);

        string Load(string citationNotes)
        {
            JsonObject root = JsonNode.Parse(new Bundle().Json())!.AsObject();
            root["source"]!["notes"] = "Parish: A";
            root["citation"]!["notes"] = citationNotes;
            return root.ToJsonString();
        }

        async Task<JsonElement> ReadCitationAsync(Guid citationId)
        {
            HttpResponseMessage response = await web.GetAsync($"/api/citations/{citationId}", ct);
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

        Bundle located = new(ExternalId: null, Film: "F", ImageNumber: "7", EntryNumber: "12");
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
        JsonElement second2 = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(SourceTitle: null, SourceId: sourceId, ExternalId: "1:1:TEST-2").Json(), ct);
        JsonElement third = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(SourceTitle: null, SourceId: sourceId, ExternalId: "1:1:TEST-3").Json(), ct);
        Assert.True(second2.GetProperty("created").GetBoolean());
        Assert.True(third.GetProperty("created").GetBoolean());
        Assert.NotEqual(second2.GetProperty("citationId").GetGuid(), third.GetProperty("citationId").GetGuid());
        Assert.Equal(4, await testDb.CountAsync("""SELECT count(*) FROM "Citations" """, ct));

        long[] counts = await CountsAsync(testDb, ct);
        await McpTestClient.AssertRefusedAsync(client, "add_source_bundle", new Bundle(SourceTitle: null, SourceId: sourceId, ExternalId: null).Json(), "natural_key_required", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", new Bundle(SourceTitle: null, SourceId: sourceId, ExternalId: null, Film: "F", ImageNumber: "9").Json(), "natural_key_required", ct);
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

        Bundle citation = new(ExternalId: "1:1:TEST-A", Film: "F", ImageNumber: "7", EntryNumber: "12");
        await McpTestClient.CallOkAsync(client, "add_source_bundle", citation.Json(), ct);

        long[] counts = await CountsAsync(testDb, ct);
        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", (citation with { ExternalId = "1:1:TEST-B", FirstFactValue = "other" }).Json(), "citation_exists", ct);
        Assert.Equal(counts, await CountsAsync(testDb, ct));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Facts" WHERE "Value" = 'first' """, ct));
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

        // Two sources with one title, as a tree loaded before sources were matched by title can hold, each with its own citation.
        Bundle earlier = new(ExternalId: null, Film: "F", ImageNumber: "7", EntryNumber: "12");
        Bundle later = new(SourceTitle: "Register Later", ExternalId: "1:1:TEST-L", Film: "F", ImageNumber: "8", EntryNumber: "13");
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

    // The records a change may point at: another source, an existing person and another place.
    private sealed record Existing(Guid OtherSource, Guid Person, Guid OtherPlace);

    // What a re-load does when one value of the bundle differs, keyed by the record and property that holds the value.
    // A property with no citation here must be listed in NotCompared with the reason.
    private static readonly Dictionary<string, Action<JsonObject, Existing>> Changes = new()
    {
        ["NewSource.Notes"] = (b, _) => b["source"]!["notes"] = "Parish: B",
        ["NewSource.DateAsWritten"] = (b, _) => b["source"]!["dateAsWritten"] = "Censo de 1904",
        ["NewSource.Date"] = (b, _) => b["source"]!["date"] = "1904",
        ["NewSource.Holdings"] = (b, _) => b["source"]!["holdings"]![0]!["note"] = "film",
        ["NewCitation.Book"] = (b, _) => b["citation"]!["book"] = "2",
        ["NewCitation.Folio"] = (b, _) => b["citation"]!["folio"] = "2",
        ["NewCitation.FolioSide"] = (b, _) => b["citation"]!["folioSide"] = "verso",
        ["NewCitation.EntryNumber"] = (b, _) => b["citation"]!["entryNumber"] = "2",
        ["NewCitation.Film"] = (b, _) => b["citation"]!["film"] = "G",
        ["NewCitation.ImageNumber"] = (b, _) => b["citation"]!["imageNumber"] = "2",
        ["NewCitation.Url"] = (b, _) => b["citation"]!["url"] = "https://example.org/2",
        ["NewCitation.AccessDate"] = (b, _) => b["citation"]!["accessDate"] = "2026-12-02",
        ["NewCitation.DateAsWritten"] = (b, _) => b["citation"]!["dateAsWritten"] = "quince de Octubre",
        ["NewCitation.Date"] = (b, _) => b["citation"]!["date"] = "1917-10-15",
        ["NewCitation.Notes"] = (b, _) => b["citation"]!["notes"] = "Fee: 2",
        ["NewCitationName.NameAsWritten"] = (b, _) => b["names"]![0]!["nameAsWritten"] = "Anna",
        ["NewCitationName.Description"] = (b, _) => b["names"]![0]!["description"] = "otra",
        ["NewCitationName.PersonId"] = (b, existing) => b["names"]![2]!["personId"] = existing.Person.ToString(),
        ["NewCitationName.Person"] = (b, _) => b["names"]![3]!["person"] = new JsonObject { ["nameAsWritten"] = "Maria" },
        ["NewCitationFact.Value"] = (b, _) => b["facts"]![0]!["value"] = "2",
        ["NewCitationFact.DateAsWritten"] = (b, _) => b["facts"]![0]!["dateAsWritten"] = "en 1918",
        ["NewCitationFact.Date"] = (b, _) => b["facts"]![0]!["date"] = "1918",
        ["NewCitationFact.PlaceAsWritten"] = (b, _) => b["facts"]![0]!["placeAsWritten"] = "otra iglesia",
        ["NewCitationFact.PlaceId"] = (b, existing) => b["facts"]![0]!["placeId"] = existing.OtherPlace.ToString(),
        ["NewCitationFact.Quote"] = (b, _) => b["facts"]![0]!["quote"] = "bautizo",
        ["NewCitationFact.Note"] = (b, _) => b["facts"]![0]!["note"] = "otra nota",
        ["NewCitationFact.FactNotes"] = (b, _) => b["facts"]![0]!["factNotes"] = "otras razones",
        ["NewCitationRelationship.RelationshipType"] = (b, _) => b["relationships"]![0]!["relationshipType"] = "adopted",
        ["NewCitationRelationship.Status"] = (b, _) => b["relationships"]![0]!["status"] = "challenged",
        ["NewCitationRelationship.Quote"] = (b, _) => b["relationships"]![0]!["quote"] = "hijo de",
        ["NewCitationRelationship.Note"] = (b, _) => b["relationships"]![0]!["note"] = "otra nota",
        ["NewCitationRelationship.RelationshipNotes"] = (b, _) => b["relationships"]![0]!["relationshipNotes"] = "otras razones",
    };

    private static readonly Dictionary<string, string> NotCompared = new()
    {
        ["NewSource.Title"] = "finds the source, so another title is another source",
        ["NewCitation.ExternalId"] = "finds the citation, so another value is another citation",
        ["NewCitationName.Ref"] = "names a name within the bundle and is not stored",
        ["NewCitationPerson.NameAsWritten"] = "makes the person of a name that is not linked yet; a linked name keeps its person",
        ["NewCitationPerson.Sex"] = "makes the person of a name that is not linked yet; a linked name keeps its person",
        ["NewCitationPerson.LivingStatus"] = "makes the person of a name that is not linked yet; a linked name keeps its person",
        ["NewCitationPerson.NameParts"] = "makes the person of a name that is not linked yet; a linked name keeps its person",
        ["NewCitationPerson.ExternalId"] = "finds or makes the person of a name that is not linked yet; a linked name keeps its person",
        ["NewCitationFact.Type"] = "a different type is not the stored fact, so the load is refused and writes nothing",
        ["NewCitationFact.Participants"] = "compared through the properties of each participant",
        ["NewCitationFact.Order"] = "set when the fact is created; a re-load ignores a change to it",
        ["NewCitationFact.Ref"] = "names a fact within the bundle and is not stored",
        ["NewCitationFact.FactId"] = "a factId other than the stored one is not the stored fact, so the load is refused and writes nothing",
        ["NewCitationFact.SameAs"] = "points at an earlier item of the bundle; one that is not the stored fact is refused and writes nothing",
        ["NewCitationFactParticipant.Name"] = "other people are not the stored fact, so the load is refused and writes nothing",
        ["NewCitationFactParticipant.Role"] = "set when the participant is created; a re-load ignores a change to it",
        ["NewCitationFactParticipant.RoleAsWritten"] = "set when the participant is created; a re-load ignores a change to it",
        ["NewCitationRelationship.Kind"] = "only parent_child is accepted; any other kind is refused with invalid_value and writes nothing",
        ["NewCitationRelationship.From"] = "other people are not the stored relationship, so the load is refused and writes nothing",
        ["NewCitationRelationship.To"] = "other people are not the stored relationship, so the load is refused and writes nothing",
        ["NewCitationRelationship.Order"] = "set when the relationship is created; a re-load ignores a change to it",
    };

    // Linking a name cannot be undone, so loading the original again writes nothing after these.
    private static readonly string[] LinksAName = ["NewCitationName.PersonId", "NewCitationName.Person"];

    [Fact]
    public async Task Changing_any_one_value_of_a_loaded_bundle_makes_the_next_load_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        // A value the bundle can carry and this test does not change would let a re-load that ignores it pass unseen.
        Type[] records =
        [
            typeof(NewSource), typeof(NewCitation), typeof(NewCitationName), typeof(NewCitationPerson), typeof(NewCitationFact),
            typeof(NewCitationFactParticipant), typeof(NewCitationRelationship),
        ];
        IEnumerable<string> carried = records.SelectMany(r => r.GetProperties().Select(p => $"{r.Name}.{p.Name}"));
        Assert.Equal(carried.Order(StringComparer.Ordinal), Changes.Keys.Concat(NotCompared.Keys).Order(StringComparer.Ordinal));

        JsonElement other = await McpTestClient.CallOkAsync(client, "add_source_bundle", new Bundle(SourceTitle: "Register O", ExternalId: "1:1:OTHER").Json(), ct);
        Guid person = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        Guid place = await McpTestClient.CreatePlaceAsync(client, "Jandig", null, ct);
        Guid otherPlace = await McpTestClient.CreatePlaceAsync(client, "Loon", null, ct);
        Existing existing = new(other.GetProperty("sourceId").GetGuid(), person, otherPlace);

        string original = $$$"""
            {
              "source": {"title": "Register R", "dateAsWritten": "Censo de 1903", "date": "1903",
                "holdings": [{"repositoryName": "Diocesan archive", "note": "original"}]},
              "citation": {"dateAsWritten": "catorce de Octubre", "date": "1917-10-14", "book": "1", "folio": "1", "folioSide": "recto", "entryNumber": "1", "film": "F", "imageNumber": "1",
                "url": "https://example.org/1", "accessDate": "2026-12-01",
                "externalId": {"system": "familysearch", "value": "1:1:TEST-1"}},
              "names": [
                {"ref": "a", "nameAsWritten": "Ana", "description": "niña", "person": {"nameAsWritten": "Ana"}},
                {"ref": "b", "nameAsWritten": "Luis", "person": {"nameAsWritten": "Luis"}},
                {"ref": "c", "nameAsWritten": "Pedro"},
                {"ref": "d", "nameAsWritten": "Maria"}],
              "facts": [{"type": "death", "value": "1", "dateAsWritten": "en 1917", "date": "1917", "placeAsWritten": "esta iglesia",
                "placeId": "{{{place}}}", "participants": [{"name": "a", "role": "subject", "roleAsWritten": "hija"}],
                "quote": "bautizó", "note": "una nota", "factNotes": "razones"}],
              "relationships": [{"kind": "parent_child", "from": "b", "to": "a", "relationshipType": "birth", "status": "proven",
                "quote": "hija de", "note": "otra", "relationshipNotes": "razones"}]
            }
            """;
        await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct);
        Assert.Null(BatchIdOf(await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct)));

        foreach ((string property, Action<JsonObject, Existing> change) in Changes)
        {
            JsonObject changed = JsonNode.Parse(original)!.AsObject();
            change(changed, existing);
            JsonElement result = await McpTestClient.CallOkAsync(client, "add_source_bundle", changed.ToJsonString(), ct);
            Assert.True(BatchIdOf(result) is not null, $"A changed {property} was not written.");
            Assert.False(result.GetProperty("created").GetBoolean());

            // Back to the original, so the next change is the only difference.
            JsonElement restored = await McpTestClient.CallOkAsync(client, "add_source_bundle", original, ct);
            Assert.Equal(!LinksAName.Contains(property), BatchIdOf(restored) is not null);
        }
    }

    [Fact]
    public async Task A_reload_updates_the_record_date_of_the_citation_and_of_the_source_and_writes_nothing_when_they_are_the_same()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        string Load(string? citationDate, string sourceDate)
        {
            JsonObject root = JsonNode.Parse(new Bundle().Json())!.AsObject();
            root["source"] = new JsonObject { ["title"] = "Register R", ["date"] = sourceDate };
            if (citationDate is not null)
            {
                root["citation"]!["date"] = citationDate;
            }

            root["facts"] = new JsonArray(new JsonObject
            {
                ["type"] = "residence",
                ["placeAsWritten"] = "Jandig",
                ["participants"] = new JsonArray(new JsonObject { ["name"] = "a", ["role"] = "subject" }),
            });
            return root.ToJsonString();
        }

        async Task<JsonElement> RecordDateAsync(Guid person)
        {
            JsonElement read = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{person}}}"}""", ct);
            JsonElement fact = Assert.Single(read.GetProperty("facts").EnumerateArray());
            return fact.GetProperty("citations")[0].GetProperty("recordDate").Clone();
        }

        const string Span = "bet 1915-12-01 and 1918-10-31";
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load("1917-10-14", Span), ct);
        Guid ana = first.GetProperty("names")[0].GetProperty("personId").GetGuid();
        Assert.Equal("1917-10-14", (await RecordDateAsync(ana)).GetProperty("normalized").GetString());

        Assert.Null(BatchIdOf(await McpTestClient.CallOkAsync(client, "add_source_bundle", Load("1917-10-14", Span), ct)));

        JsonElement withoutCitationDate = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load(null, Span), ct);
        Assert.NotNull(BatchIdOf(withoutCitationDate));
        Assert.Equal("1918-10-31", (await RecordDateAsync(ana)).GetProperty("sortDateEnd").GetString());

        JsonElement newSourceDate = await McpTestClient.CallOkAsync(client, "add_source_bundle", Load(null, "1903"), ct);
        Assert.NotNull(BatchIdOf(newSourceDate));
        Assert.Equal("1903", (await RecordDateAsync(ana)).GetProperty("normalized").GetString());
    }

    // A citation of the new shape: three names (a new person, a person found by FamilySearch ID, nobody), a baptism fact, a fact that
    // points at an existing birth, and a parent-child relationship.
    private static string CitationJson(Guid birth, Action<JsonObject>? edit = null)
    {
        JsonObject root = JsonNode.Parse($$$$"""
            {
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

    private static async Task<Guid> CreateBirthAsync(McpClient client, CancellationToken ct)
    {
        Guid zeta = await McpTestClient.CreatePersonAsync(client, "Zeta", ct);
        JsonElement birth = await McpTestClient.CallOkAsync(
            client,
            "create_conclusion",
            $$$"""{"kind": "fact", "fact": {"type": "birth", "date": "abt 1891", "participants": [{"personId": "{{{zeta}}}", "role": "child"}]}}""",
            ct);
        return birth.GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task A_bundle_that_gives_a_value_to_a_birth_it_points_at_is_refused()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid birth = await CreateBirthAsync(client, ct);

        await McpTestClient.AssertRefusedAsync(
            client, "add_source_bundle", CitationJson(birth, root => root["facts"]![1]!["value"] = "x"), "invalid_value", ct);

        Assert.Equal(0, await new TestDb(connectionString).CountAsync("""SELECT count(*) FROM "Facts" WHERE "Id" = @id AND "Value" IS NOT NULL""", ct, ("id", birth)));
    }

    [Fact]
    public async Task A_bundle_writes_notes_on_what_it_creates_and_a_reload_keeps_notes_it_does_not_give()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        static string Notes(string value, string? factNotes, string? relationshipNotes)
        {
            JsonObject fact = new()
            {
                ["type"] = "occupation",
                ["value"] = value,
                ["participants"] = new JsonArray(new JsonObject { ["name"] = "a", ["role"] = "subject" }),
            };
            JsonObject relationship = new() { ["kind"] = "parent_child", ["from"] = "b", ["to"] = "a" };
            if (factNotes is not null)
            {
                fact["factNotes"] = factNotes;
            }

            if (relationshipNotes is not null)
            {
                relationship["relationshipNotes"] = relationshipNotes;
            }

            return new JsonObject
            {
                ["source"] = new JsonObject { ["title"] = "Register N" },
                ["citation"] = new JsonObject { ["film"] = "F", ["imageNumber"] = "1", ["entryNumber"] = "1" },
                ["names"] = new JsonArray(
                    new JsonObject { ["ref"] = "a", ["nameAsWritten"] = "Ana", ["person"] = new JsonObject { ["nameAsWritten"] = "Ana" } },
                    new JsonObject { ["ref"] = "b", ["nameAsWritten"] = "Luis", ["person"] = new JsonObject { ["nameAsWritten"] = "Luis" } }),
                ["facts"] = new JsonArray(fact),
                ["relationships"] = new JsonArray(relationship),
            }.ToJsonString();
        }

        async Task<(string? Fact, string? Relationship, string? Value)> ReadAsync(Guid person)
        {
            JsonElement read = await McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{person}}}"}""", ct);
            JsonElement fact = Assert.Single(read.GetProperty("facts").EnumerateArray());
            JsonElement relationship = Assert.Single(read.GetProperty("relationships").EnumerateArray());
            return (
                fact.GetProperty("untrusted").GetProperty("notes").GetString(),
                relationship.GetProperty("untrusted").GetProperty("notes").GetString(),
                fact.GetProperty("untrusted").GetProperty("value").GetString());
        }

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", Notes("one", "a", "b"), ct);
        Guid ana = first.GetProperty("names")[0].GetProperty("personId").GetGuid();
        Assert.Equal(("a", "b", "one"), await ReadAsync(ana));

        JsonElement second = await McpTestClient.CallOkAsync(client, "add_source_bundle", Notes("two", null, null), ct);
        Assert.NotNull(BatchIdOf(second));
        Assert.Equal(("a", "b", "two"), await ReadAsync(ana));

        await McpTestClient.CallOkAsync(client, "add_source_bundle", Notes("two", "c", "d"), ct);
        Assert.Equal(("c", "d", "two"), await ReadAsync(ana));
    }

    [Fact]
    public async Task Loading_a_citation_again_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid birth = await CreateBirthAsync(client, ct);

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);
        Assert.NotNull(BatchIdOf(first));
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        JsonElement second = await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);

        Assert.Null(BatchIdOf(second));
        Assert.False(second.GetProperty("created").GetBoolean());
        Assert.Equal(first.GetProperty("citationId").GetGuid(), second.GetProperty("citationId").GetGuid());
        Assert.Equal(first.GetProperty("names").GetRawText(), second.GetProperty("names").GetRawText());
        Assert.Equal(first.GetProperty("facts").GetRawText(), second.GetProperty("facts").GetRawText());
        Assert.Equal(first.GetProperty("relationships").GetRawText(), second.GetProperty("relationships").GetRawText());
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));
    }

    [Fact]
    public async Task A_changed_citation_updates_only_the_rows_that_changed()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid birth = await CreateBirthAsync(client, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root =>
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
                """SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Update' AND "VersionAfter" = 2 AND "RecordType" IN ('citation_name', 'fact', 'citation_link')""",
                ct,
                ("id", batchId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "CitationNames" WHERE "Version" = 2 AND "Description" = 'padrino de pila'""", ct));
        Assert.Equal(2, await testDb.CountAsync("""SELECT count(*) FROM "CitationNames" WHERE "Version" = 1""", ct));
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
        Guid birth = await CreateBirthAsync(client, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        long version = await testDb.CountAsync("""SELECT "Version"::bigint FROM "Facts" WHERE "Type" = 'birth' """, ct);

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root =>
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
        Guid birth = await CreateBirthAsync(client, ct);
        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);
        Guid pedro = await McpTestClient.CreatePersonAsync(client, "Pedro", ct);
        Guid luis = first.GetProperty("names")[1].GetProperty("personId").GetGuid();

        JsonElement result = await McpTestClient.CallOkAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root =>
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
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Link' AND "RecordType" = 'citation_name' AND "VersionAfter" = 2""", ct, ("id", batchId)));
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = @id AND "OperationType" = 'Create' AND "RecordType" = 'citation_name' """, ct, ("id", batchId)));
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
        Guid birth = await CreateBirthAsync(client, ct);
        await McpTestClient.CallOkAsync(client, "add_source_bundle", CitationJson(birth), ct);
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);

        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root => root["facts"]!.AsArray().Insert(
                0, JsonNode.Parse("""{"type": "residence", "participants": [{"name": "ana", "role": "subject"}]}"""))),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root => root["facts"]![0]!["participants"]![0]!["name"] = "luis"),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root => root["facts"]![1]!["factId"] = Guid.NewGuid().ToString()),
            "fact_mismatch",
            ct);
        await McpTestClient.AssertRefusedAsync(
            client,
            "add_source_bundle",
            CitationJson(birth, root =>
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

        JsonObject call = JsonNode.Parse(new Bundle(Key: "repository-key").Json())!.AsObject();
        call["source"]!["holdings"] = new JsonArray(new JsonObject { ["repositoryName"] = "Diocesan archive" });
        string json = call.ToJsonString();

        JsonElement first = await McpTestClient.CallOkAsync(client, "add_source_bundle", json, ct);
        JsonElement retry = await McpTestClient.CallOkAsync(client, "add_source_bundle", json, ct);

        Assert.Equal(BatchIdOf(first), BatchIdOf(retry));
        Assert.True(retry.GetProperty("created").GetBoolean());
        Assert.Equal(1, await testDb.CountAsync("""SELECT count(*) FROM "Repositories" """, ct));
    }
}