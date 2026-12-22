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
        await McpTestClient.AssertRefusedAsync(client, "create_person", Create("PJJW-YBJ", "Someone Else"), "external_id_exists", ct);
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
            $$$"""{"personId": "{{{personId}}}", "externalId": {"system": "familysearch", "value": "{{{value}}}"}}""";
        static string Change(Guid externalIdId, string value) =>
            $$$"""{"externalIdId": "{{{externalIdId}}}", "externalId": {"system": "familysearch", "value": "{{{value}}}"}}""";

        JsonElement added = await McpTestClient.CallOkAsync(client, "create_external_id", Add(ana, "LZ6M-QX4"), ct);
        Guid externalIdId = added.GetProperty("externalIdId").GetGuid();
        Guid batchId = added.GetProperty("batchId").GetGuid();
        Assert.Equal(1, await testDb.CountAsync($"""SELECT count(*) FROM "AuditEntries" WHERE "BatchId" = '{batchId}' AND "RecordType" = 'external_id' """, ct));
        Assert.Equal(ana, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX4", ct));

        JsonElement listed = Assert.Single((await McpTestClient.GetPersonAsync(client, ana, ct))
            .GetProperty("externalIds").EnumerateArray());
        Assert.Equal(externalIdId, listed.GetProperty("id").GetGuid());

        // Refused, writing nothing: the ID another person carries, the ID this person already carries, and a missing person.
        long[] counts = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        await McpTestClient.AssertRefusedAsync(client, "create_external_id", Add(ana, "G4K2-8PN"), "external_id_exists", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_external_id", Add(ana, "LZ6M-QX4"), "external_id_exists", ct);
        await McpTestClient.AssertRefusedAsync(client, "create_external_id", Add(Guid.NewGuid(), "NEW1-234"), "record_not_found", ct);
        await McpTestClient.AssertRefusedAsync(client, "update_external_id", Change(externalIdId, "G4K2-8PN"), "external_id_exists", ct);
        await McpTestClient.AssertRefusedAsync(client, "update_external_id", Change(Guid.NewGuid(), "NEW1-234"), "record_not_found", ct);

        // Refused, writing nothing: a FamilySearch value that is not a tree person ID as FamilySearch writes it.
        foreach (string notAnId in new[] { "https://www.familysearch.org/tree/person/details/NEW1-234", "new1-234", "NEW1234", "1:1:QV9X-TGHN" })
        {
            await McpTestClient.AssertRefusedAsync(client, "create_external_id", Add(ana, notAnId), "invalid_value", ct);
            await McpTestClient.AssertRefusedAsync(client, "update_external_id", Change(externalIdId, notAnId), "invalid_value", ct);
        }

        await McpTestClient.AssertRefusedAsync(
            client, "create_person", """{"nameAsWritten": "Luis", "externalId": {"system": "familysearch", "value": "familysearch.org/ark:/61903/4:1:NEW1-234"}}""", "invalid_value", ct);
        Assert.Equal(counts, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        // Saving the value an external ID already holds is no conflict with itself.
        await McpTestClient.CallOkAsync(client, "update_external_id", Change(externalIdId, "LZ6M-QX4"), ct);
        await McpTestClient.CallOkAsync(client, "update_external_id", Change(externalIdId, "LZ6M-QX5"), ct);
        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX4", ct));
        Assert.Equal(ana, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));

        await McpTestClient.CallOkAsync(client, "delete_external_id", $$$"""{"externalIdId": "{{{externalIdId}}}"}""", ct);
        Assert.Null(await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));
        await McpTestClient.AssertRefusedAsync(client, "delete_external_id", $$$"""{"externalIdId": "{{{externalIdId}}}"}""", "record_not_found", ct);

        // A deleted external ID frees its value for another person.
        await McpTestClient.CallOkAsync(client, "create_external_id", Add(other, "LZ6M-QX5"), ct);
        Assert.Equal(other, await McpTestClient.FindPersonByExternalIdAsync(client, "LZ6M-QX5", ct));
    }
}
