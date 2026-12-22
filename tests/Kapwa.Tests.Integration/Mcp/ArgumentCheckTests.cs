using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class ArgumentCheckTests(PostgresFixture postgres)
{
    private const string SearchFields = "{kind, query, url, externalId, limit}";

    [Fact]
    public async Task A_search_whose_arguments_do_not_fit_is_told_which_what_came_and_what_is_expected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        foreach ((string arguments, string expected) in new[]
        {
            // The form search took before it took several.
            ("""{"kind": "place", "query": "Barrio, Town"}""", $"searches is required: an array of objects {SearchFields}. Received: kind, query."),
            ("{}", $"searches is required: an array of objects {SearchFields}. Received: no arguments."),
            ("""{"searches": "[{\"kind\": \"place\", \"query\": \"Barrio\"}]"}""", $"searches must be an array of objects {SearchFields}; received a string."),
            ("""{"searches": ["Barrio"]}""", "searches[0] must be an object {kind, query, url, externalId, limit}; received a string."),
            ("""{"searches": [{"kind": "place", "query": "Barrio"}, {"kind": "place", "quary": "Barrio"}]}""", "searches[1] takes no quary. It takes: kind, query, url, externalId, limit."),
            ("""{"searches": [{"kind": "place", "query": "Barrio", "limit": "many"}]}""", "searches[0].limit must be a whole number; received a string."),
            ("""{"searches": [{"query": "Barrio"}]}""", "searches[0].kind is required: a string."),
        })
        {
            Assert.Equal($"invalid_value: {expected}", await RefusalAsync(client, "search", arguments, ct));
        }

        // A client that holds the older schema must send kind, and the SDK reads a number written as text.
        await McpTestClient.CallOkAsync(client, "search", """{"kind": "place", "searches": [{"kind": "place", "query": "Barrio", "limit": "5"}]}""", ct);
    }

    [Fact]
    public async Task Every_tool_checks_its_arguments_and_a_write_with_an_unknown_field_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        Assert.Equal(
            "invalid_value: personIds[0] must be an ID, a UUID; received a string.",
            await RefusalAsync(client, "get_people", """{"personIds": ["nope"]}""", ct));

        long[] before = await testDb.CountRecordRowsAsync(ct, withAudit: true);
        string nested = await RefusalAsync(
            client, "add_citation", """{"source": {"title": "Register"}, "citation": {"locator": "no. 1", "note": "torn"}, "names": []}""", ct);
        Assert.StartsWith("invalid_value: citation takes no note. It takes: locator, notes, ", nested);
        string top = await RefusalAsync(
            client, "add_citation", """{"source": {"title": "Register"}, "citation": {"locator": "no. 1"}, "names": [], "notes": "torn"}""", ct);
        Assert.StartsWith("invalid_value: add_citation takes no notes. It takes: citation, names, ", top);
        Assert.Equal(before, await testDb.CountRecordRowsAsync(ct, withAudit: true));

        // Several problems are told at once, and none repeats a value sent.
        string several = await RefusalAsync(client, "create_person", """{"nameAsWritten": 7, "sex": ["secret"]}""", ct);
        Assert.Equal("invalid_value: nameAsWritten must be a string; received a number. sex must be a string; received an array.", several);
    }

    [Fact]
    public async Task Search_publishes_only_its_list_of_searches()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        JsonElement schema = Assert.Single(await client.ListToolsAsync(cancellationToken: ct), t => t.Name == "search").ProtocolTool.InputSchema;

        JsonProperty searches = Assert.Single(schema.GetProperty("properties").EnumerateObject());
        Assert.Equal("searches", searches.Name);
        Assert.Equal("array", searches.Value.GetProperty("type").GetString());
        Assert.Equal(
            ["kind", "query", "url", "externalId", "limit"],
            searches.Value.GetProperty("items").GetProperty("properties").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["searches"], schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
    }

    private static async Task<string> RefusalAsync(McpClient client, string tool, string arguments, CancellationToken ct)
    {
        ModelContextProtocol.Protocol.CallToolResult refused = await McpTestClient.CallJsonAsync(client, tool, arguments, ct);
        Assert.True(refused.IsError);
        return McpTestClient.Text(refused);
    }
}
