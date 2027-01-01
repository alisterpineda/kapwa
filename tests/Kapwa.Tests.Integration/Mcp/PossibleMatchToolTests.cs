using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class PossibleMatchToolTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Possible_match_tools_create_update_and_delete_a_possible_match()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        Guid a = await McpTestClient.CreatePersonAsync(client, "Maria Santos", ct);
        Guid b = await McpTestClient.CreatePersonAsync(client, "Maria Cruz", ct);

        JsonElement created = await McpTestClient.CallOkAsync(
            client, "create_possible_match", $$$"""{"personId": "{{{b}}}", "otherPersonId": "{{{a}}}", "notes": "Same age and village."}""", ct);
        Guid id = created.GetProperty("possibleMatchId").GetGuid();
        Assert.NotEqual(Guid.Empty, created.GetProperty("batchId").GetGuid());
        await AssertMatchAsync(status: null, followed: true, notes: "Same age and village.");

        await AssertRefusedAsync("create_possible_match", $$$"""{"personId": "{{{a}}}", "otherPersonId": "{{{b}}}"}""", "possible_match_exists");
        await AssertRefusedAsync("create_possible_match", $$$"""{"personId": "{{{a}}}", "otherPersonId": "{{{a}}}"}""", "invalid_possible_match");

        // A change keeps what it does not name.
        await McpTestClient.CallOkAsync(client, "update_possible_match", $$$"""{"possibleMatchId": "{{{id}}}", "status": "disproven"}""", ct);
        await AssertMatchAsync(status: "disproven", followed: false, notes: "Same age and village.");
        await McpTestClient.CallOkAsync(client, "update_possible_match", $$$"""{"possibleMatchId": "{{{id}}}", "clear": ["status"]}""", ct);
        await AssertMatchAsync(status: null, followed: true, notes: "Same age and village.");

        await AssertRefusedAsync("update_possible_match", $$$"""{"possibleMatchId": "{{{id}}}", "status": "proven"}""", "invalid_value");
        await AssertRefusedAsync("update_possible_match", $$$"""{"possibleMatchId": "{{{Guid.NewGuid()}}}", "notes": "None."}""", "record_not_found");

        await McpTestClient.CallOkAsync(client, "delete_possible_match", $$$"""{"possibleMatchId": "{{{id}}}"}""", ct);
        Assert.All(await PeopleAsync(), person => Assert.Empty(person.GetProperty("possibleMatches").EnumerateArray()));
        await AssertRefusedAsync("delete_possible_match", $$$"""{"possibleMatchId": "{{{id}}}"}""", "record_not_found");

        Task AssertRefusedAsync(string tool, string arguments, string code) => McpTestClient.AssertRefusedAsync(client, tool, arguments, code, ct);

        async Task<JsonElement[]> PeopleAsync() =>
        [
            .. (await McpTestClient.CallOkAsync(client, "get_people", $$$"""{"personIds": ["{{{a}}}", "{{{b}}}"]}""", ct))
                .GetProperty("people").EnumerateArray(),
        ];

        // Both people list the match, each with the other. A match with no status leaves it out.
        async Task AssertMatchAsync(string? status, bool followed, string notes)
        {
            JsonElement[] matches = [.. (await PeopleAsync()).Select(p => Assert.Single(p.GetProperty("possibleMatches").EnumerateArray()))];
            Assert.Equal([b, a], matches.Select(m => m.GetProperty("otherPerson").GetProperty("personId").GetGuid()));
            Assert.All(matches, m =>
            {
                Assert.Equal(id, m.GetProperty("id").GetGuid());
                Assert.Equal(status, m.TryGetProperty("status", out JsonElement stored) ? stored.GetString() : null);
                Assert.Equal(followed, m.GetProperty("followed").GetBoolean());
                Assert.Equal(notes, m.GetProperty("untrusted").GetProperty("notes").GetString());
            });
        }
    }
}
