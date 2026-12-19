using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class UpdateDeleteToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Update_fact_and_update_relationship_change_only_the_fields_given_and_empty_only_those_cleared()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid place = await McpTestClient.CreatePlaceAsync(client, "Manila", null, ct);
        Guid factId = (await McpTestClient.CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "birth", "date": "1890", "placeId": "{{{place}}}", "notes": "first reading", "participants": [{"personId": "{{{person}}}", "role": "child"}]}""",
            ct)).GetProperty("factId").GetGuid();

        JsonElement updated = await McpTestClient.CallOkAsync(
            client, "update_fact", $$$"""{"factId": "{{{factId}}}", "notes": "second reading"}""", ct);
        Assert.Equal(factId, updated.GetProperty("id").GetGuid());
        Assert.NotEqual(Guid.Empty, updated.GetProperty("batchId").GetGuid());
        JsonElement fact = await FactAsync(client, person, factId, ct);
        Assert.Equal("1890", fact.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal(place, fact.GetProperty("place").GetProperty("id").GetGuid());
        Assert.Equal("second reading", fact.GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.CallOkAsync(
            client, "update_fact", $$$"""{"factId": "{{{factId}}}", "clear": ["placeId"]}""", ct);
        fact = await FactAsync(client, person, factId, ct);
        Assert.Equal("1890", fact.GetProperty("date").GetProperty("normalized").GetString());
        Assert.Equal("second reading", fact.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.True(!fact.TryGetProperty("place", out JsonElement gone) || gone.ValueKind == JsonValueKind.Null);

        await McpTestClient.AssertRefusedAsync(
            client, "update_fact", $$$"""{"factId": "{{{factId}}}", "date": "1891", "clear": ["date"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_fact", $$$"""{"factId": "{{{factId}}}", "clear": ["status"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_fact", $$$"""{"factId": "{{{Guid.NewGuid()}}}", "notes": "x"}""", "record_not_found", ct);

        Guid child = await McpTestClient.CreatePersonAsync(client, "Luis Reyes", ct);
        await McpTestClient.RelateAsync(client, person, child, ct, status: "disproven");
        JsonElement relationship = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray().ToArray());
        Guid relationshipId = relationship.GetProperty("id").GetGuid();
        await McpTestClient.CallOkAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "notes": "kept"}""", ct);
        await McpTestClient.CallOkAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "relationshipType": "adopted"}""", ct);
        relationship = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray().ToArray());
        Assert.Equal("adopted", relationship.GetProperty("relationshipType").GetString());
        Assert.Equal("disproven", relationship.GetProperty("status").GetString());
        Assert.Equal("kept", relationship.GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "status": "proven"}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "status": "challenged", "clear": ["status"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "clear": ["relationshipType"]}""", "invalid_value", ct);
        await McpTestClient.CallOkAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "clear": ["status"]}""", ct);
        relationship = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray().ToArray());
        Assert.True(!relationship.TryGetProperty("status", out JsonElement cleared) || cleared.ValueKind == JsonValueKind.Null);
        await McpTestClient.CallOkAsync(
            client, "update_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}", "clear": ["notes"]}""", ct);
        relationship = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray().ToArray());
        Assert.Equal("adopted", relationship.GetProperty("relationshipType").GetString());
        Assert.True(!relationship.GetProperty("untrusted").TryGetProperty("notes", out JsonElement notes) || notes.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Delete_fact_and_delete_relationship_remove_one_no_citation_cites_and_refuse_one_a_citation_cites()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = await McpTestClient.CreatePersonAsync(client, "Ana Reyes", ct);
        Guid factId = await McpTestClient.AddFactAsync(client, "birth", "child", person, "1890", ct);
        JsonElement deleted = await McpTestClient.CallOkAsync(
            client, "delete_fact", $$$"""{"factId": "{{{factId}}}"}""", ct);
        Assert.NotEqual(Guid.Empty, deleted.GetProperty("batchId").GetGuid());
        Assert.Empty((await GetPersonAsync(client, person, ct)).GetProperty("facts").EnumerateArray());
        await McpTestClient.AssertRefusedAsync(
            client, "delete_fact", $$$"""{"factId": "{{{factId}}}"}""", "record_not_found", ct);

        Guid child = await McpTestClient.CreatePersonAsync(client, "Luis Reyes", ct);
        await McpTestClient.RelateAsync(client, person, child, ct);
        Guid relationshipId = Assert.Single((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray().ToArray())
            .GetProperty("id").GetGuid();
        await McpTestClient.CallOkAsync(client, "delete_relationship", $$$"""{"relationshipId": "{{{relationshipId}}}"}""", ct);
        Assert.Empty((await GetPersonAsync(client, person, ct)).GetProperty("relationships").EnumerateArray());

        LoadedCitation loaded = await TestCitations.LoadBaptismAsync(client, ct);
        Guid citedFact = loaded.Bundle.GetProperty("facts").EnumerateArray().First().GetProperty("factId").GetGuid();
        Guid citedRelationship = loaded.Bundle.GetProperty("relationships").EnumerateArray().First().GetProperty("relationshipId").GetGuid();

        await McpTestClient.AssertRefusedAsync(
            client, "delete_fact", $$$"""{"factId": "{{{citedFact}}}"}""", "record_in_use", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "delete_relationship", $$$"""{"relationshipId": "{{{citedRelationship}}}"}""", "record_in_use", ct);

        bool factStillCited = false;
        bool relationshipStillCited = false;
        foreach (Guid personId in loaded.Persons.Values)
        {
            JsonElement view = await GetPersonAsync(client, personId, ct);
            factStillCited |= view.GetProperty("facts").EnumerateArray()
                .Any(f => f.GetProperty("id").GetGuid() == citedFact && f.GetProperty("citations").GetArrayLength() > 0);
            relationshipStillCited |= view.GetProperty("relationships").EnumerateArray()
                .Any(r => r.GetProperty("id").GetGuid() == citedRelationship && r.GetProperty("citations").GetArrayLength() > 0);
        }

        Assert.True(factStillCited);
        Assert.True(relationshipStillCited);
    }

    private static Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        McpTestClient.CallOkAsync(client, "get_person", $$$"""{"personId": "{{{personId}}}"}""", ct);

    [Fact]
    public async Task A_persons_notes_are_given_on_create_changed_and_cleared_and_their_sex_is_kept()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = (await McpTestClient.CallOkAsync(
            client,
            "create_person",
            """{"nameAsWritten": "Ana Reyes", "sex": "female", "notes": "Look for her in the 1903 census"}""",
            ct)).GetProperty("personId").GetGuid();
        JsonElement read = await GetPersonAsync(client, person, ct);
        Assert.Equal("Look for her in the 1903 census", read.GetProperty("untrusted").GetProperty("notes").GetString());

        JsonElement updated = await McpTestClient.CallOkAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "notes": "Not in the 1903 census"}""", ct);
        Assert.Equal(person, updated.GetProperty("id").GetGuid());
        read = await GetPersonAsync(client, person, ct);
        Assert.Equal("Not in the 1903 census", read.GetProperty("untrusted").GetProperty("notes").GetString());
        Assert.Equal("female", read.GetProperty("sex").GetString());

        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{person}}}", "clear": ["status"]}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(
            client, "update_person", $$$"""{"personId": "{{{Guid.NewGuid()}}}", "notes": "x"}""", "record_not_found", ct);

        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "clear": ["notes"]}""", ct);
        read = await GetPersonAsync(client, person, ct);
        Assert.True(!read.GetProperty("untrusted").TryGetProperty("notes", out JsonElement cleared) || cleared.ValueKind == JsonValueKind.Null);
        Assert.Equal("female", read.GetProperty("sex").GetString());
    }

    [Fact]
    public async Task Update_person_sets_the_sex_given_keeps_it_when_left_out_and_never_empties_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Guid person = (await McpTestClient.CallOkAsync(
            client, "create_person", """{"nameAsWritten": "Ana Reyes", "sex": "female", "notes": "Seen in 1903"}""", ct)).GetProperty("personId").GetGuid();

        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "sex": "male"}""", ct);
        JsonElement read = await GetPersonAsync(client, person, ct);
        Assert.Equal("male", read.GetProperty("sex").GetString());
        Assert.Equal("Seen in 1903", read.GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.CallOkAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "notes": "Seen in 1910"}""", ct);
        read = await GetPersonAsync(client, person, ct);
        Assert.Equal("male", read.GetProperty("sex").GetString());
        Assert.Equal("Seen in 1910", read.GetProperty("untrusted").GetProperty("notes").GetString());

        await McpTestClient.AssertRefusedAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "sex": "robot"}""", "invalid_value", ct);
        await McpTestClient.AssertRefusedAsync(client, "update_person", $$$"""{"personId": "{{{person}}}", "clear": ["sex"]}""", "invalid_value", ct);
        Assert.Equal("male", (await GetPersonAsync(client, person, ct)).GetProperty("sex").GetString());
    }

    private static async Task<JsonElement> FactAsync(McpClient client, Guid personId, Guid factId, CancellationToken ct) =>
        (await GetPersonAsync(client, personId, ct)).GetProperty("facts").EnumerateArray().Single(f => f.GetProperty("id").GetGuid() == factId);
}
