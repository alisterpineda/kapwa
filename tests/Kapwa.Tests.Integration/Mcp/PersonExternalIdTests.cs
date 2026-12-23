using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class PersonExternalIdTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_person_created_with_an_external_ID_is_found_by_it_and_cannot_be_created_twice()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        static string Create(string value, string name, string system = "familysearch") =>
            $$$"""
            {"nameAsWritten": "{{{name}}}", "externalId": {"system": "{{{system}}}", "value": "{{{value}}}"}}
            """;

        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "PJJW-YBJ", ct));

        JsonElement created = await McpTestClient.CallOkAsync(client, "create_person", Create("PJJW-YBJ", "Antonio Alagon"), ct);
        Guid batchId = created.GetProperty("batchId").GetGuid();
        Guid personId = created.GetProperty("personId").GetGuid();
        foreach (string recordType in new[] { "person", "person_name", "external_id" })
        {
            Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = '{recordType}' """, ct));
        }

        Assert.Equal(personId, await McpTestClient.FindPersonByExternalIdAsync(client, "PJJW-YBJ", ct));
        JsonElement hit = Assert.Single((await McpTestClient.SearchAsync(client, """{"kind": "person", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", ct))
            .GetProperty("results").EnumerateArray());
        Assert.Equal("Antonio Alagon", hit.GetProperty("untrusted").GetProperty("nameAsWritten").GetString());

        JsonElement view = await McpTestClient.GetPersonAsync(client, personId, ct);
        Assert.Equal("Antonio Alagon", Assert.Single(view.GetProperty("names").EnumerateArray()).GetProperty("untrusted").GetProperty("nameAsWritten").GetString());
        JsonElement externalId = Assert.Single(view.GetProperty("externalIds").EnumerateArray());
        Assert.Equal("familysearch", externalId.GetProperty("system").GetString());
        Assert.Equal("PJJW-YBJ", externalId.GetProperty("untrusted").GetProperty("value").GetString());
        Assert.False(externalId.TryGetProperty("value", out _));

        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("PJJW-NEW", "Ana", system: "ancestry"), "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("  ", "Ana"), "invalid_text", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "person", "externalId": {"system": "ancestry", "value": "PJJW-YBJ"}}""", "invalid_value", ct);
        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "person", "externalId": {"system": "familysearch", "value": " "}}""", "invalid_text", ct);
        await McpTestClient.AssertSearchRefusedAsync(client, """{"kind": "place", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", "invalid_value", ct);

        // With a name beside it, the ID decides, and the name does not have to match.
        JsonElement both = await McpTestClient.SearchAsync(
            client, """{"kind": "person", "query": "Nobody", "externalId": {"system": "familysearch", "value": "PJJW-YBJ"}}""", ct);
        Assert.Equal(personId, Assert.Single(both.GetProperty("results").EnumerateArray()).GetProperty("id").GetGuid());

        // Another person may be created with the ID.
        await McpTestClient.CallOkAsync(client, "create_person", Create("PJJW-YBJ", "Someone Else"), ct);
    }

    [Fact]
    public async Task An_existing_person_is_given_an_external_ID_which_is_then_changed_and_deleted()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        TestDb testDb = new(connectionString);

        Guid ana = (await McpTestClient.CallOkAsync(client, "create_person", """{"nameAsWritten": "Ana Reyes"}""", ct)).GetProperty("personId").GetGuid();
        Guid other = (await McpTestClient.CallOkAsync(
            client, "create_person", """{"nameAsWritten": "Juan Cruz", "externalId": {"system": "familysearch", "value": "G4K2-8PN"}}""", ct))
            .GetProperty("personId").GetGuid();

        static string Add(Guid personId, string value) =>
            $$$"""{"personId": "{{{personId}}}", "addExternalIds": [{"system": "familysearch", "value": "{{{value}}}"}]}""";
        static string Change(Guid personId, Guid externalIdId, string value) =>
            $$$"""{"personId": "{{{personId}}}", "changeExternalIds": [{"id": "{{{externalIdId}}}", "system": "familysearch", "value": "{{{value}}}"}]}""";
        static string Remove(Guid personId, Guid externalIdId) =>
            $$$"""{"personId": "{{{personId}}}", "removeExternalIdIds": ["{{{externalIdId}}}"]}""";
        Task<JsonElement> UpdateAsync(string json) => McpTestClient.CallOkAsync(client, "update_person", json, ct);
        Task AssertRefusedAsync(string json, string code) => McpTestClient.AssertRefusedAsync(client, "update_person", json, code, ct);
        Task<Guid> ExternalIdOfAsync(Guid personId) => McpTestClient.ExternalIdOfAsync(client, personId, ct);

        // A name and an external ID added in one call share a batch.
        JsonElement added = await UpdateAsync(
            $$$"""{"personId": "{{{ana}}}", "addNames": [{"nameAsWritten": "Anita"}], "addExternalIds": [{"system": "familysearch", "value": "LZ6M-QX4"}]}""");
        Guid batchId = added.GetProperty("batchId").GetGuid();
        foreach (string recordType in new[] { "external_id", "person_name" })
        {
            Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = '{recordType}' """, ct));
        }

        Assert.Equal(ana, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX4", ct));
        Guid externalIdId = await ExternalIdOfAsync(ana);
        Guid othersId = await ExternalIdOfAsync(other);

        // Refused, writing nothing: an ID this person carries, a missing person, and an external ID that is not this person's.
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await AssertRefusedAsync(Add(ana, "LZ6M-QX4"), "external_id_exists");
        await AssertRefusedAsync(Add(Guid.NewGuid(), "NEW1-234"), "record_not_found");
        await AssertRefusedAsync(Change(ana, Guid.NewGuid(), "NEW1-234"), "record_not_found");
        await AssertRefusedAsync(Change(ana, othersId, "NEW1-234"), "record_not_found");
        await AssertRefusedAsync(Remove(ana, othersId), "record_not_found");

        // One listed twice, one both changed and removed, and null items.
        string item = $$$"""{"id": "{{{externalIdId}}}", "system": "familysearch", "value": "NEW1-234"}""";
        foreach (string lists in new[]
        {
            $$$""" "changeExternalIds": [{{{item}}}, {{{item}}}] """,
            $$$""" "removeExternalIdIds": ["{{{externalIdId}}}", "{{{externalIdId}}}"] """,
            $$$""" "changeExternalIds": [{{{item}}}], "removeExternalIdIds": ["{{{externalIdId}}}"] """,
            """ "addExternalIds": [null] """,
            """ "changeExternalIds": [null] """,
        })
        {
            await AssertRefusedAsync($$$"""{"personId": "{{{ana}}}", {{{lists}}}}""", "invalid_value");
        }

        // A refused external ID keeps the call's other changes from being written.
        await AssertRefusedAsync(
            $$$"""{"personId": "{{{ana}}}", "sex": "female", "addNames": [{"nameAsWritten": "Annie"}], "addExternalIds": [{"system": "familysearch", "value": "LZ6M-QX4"}]}""",
            "external_id_exists");

        // Refused, writing nothing: a FamilySearch value that is not a tree person ID as FamilySearch writes it.
        foreach (string notAnId in new[] { "https://www.familysearch.org/tree/person/details/NEW1-234", "new1-234", "NEW1234", "1:1:QV9X-TGHN" })
        {
            await AssertRefusedAsync(Add(ana, notAnId), "invalid_value");
            await AssertRefusedAsync(Change(ana, externalIdId, notAnId), "invalid_value");
        }

        await McpTestClient.AssertRefusedAsync(
            client, "create_person", """{"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "familysearch.org/ark:/61903/4:1:NEW1-234"}}""", "invalid_value", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        // Saving the value an external ID already holds is no conflict with itself.
        await UpdateAsync(Change(ana, externalIdId, "LZ6M-QX4"));
        await UpdateAsync(Change(ana, externalIdId, "LZ6M-QX5"));
        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX4", ct));
        Assert.Equal(ana, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));

        // A value removed can be added again in the same call.
        await UpdateAsync($$$"""{"personId": "{{{ana}}}", "removeExternalIdIds": ["{{{externalIdId}}}"], "addExternalIds": [{"system": "familysearch", "value": "LZ6M-QX5"}]}""");
        Guid again = await ExternalIdOfAsync(ana);
        Assert.NotEqual(externalIdId, again);

        await UpdateAsync(Remove(ana, again));
        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));
        await AssertRefusedAsync(Remove(ana, again), "record_not_found");

        // A removed value can be given to another person, who is then found by it.
        await UpdateAsync(Add(other, "LZ6M-QX5"));
        Assert.Equal(other, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));

        // One of a person's external IDs cannot be changed into another they carry.
        await AssertRefusedAsync(Change(other, othersId, "LZ6M-QX5"), "external_id_exists");

        // An ID another person carries can be added, and changed to.
        await UpdateAsync(Add(ana, "G4K2-8PN"));
        await UpdateAsync(Change(ana, await ExternalIdOfAsync(ana), "LZ6M-QX5"));
        Assert.Equal("LZ6M-QX5", Assert.Single((await McpTestClient.GetPersonAsync(client, ana, ct)).GetProperty("externalIds").EnumerateArray())
            .GetProperty("untrusted").GetProperty("value").GetString());
    }
}
