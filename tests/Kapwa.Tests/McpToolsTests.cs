using System.Text.Json;

using Kapwa.Core.Model;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpToolsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Who_am_i_returns_the_token_user_client_and_scopes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        (string readToken, User readUser, AccessToken readRow) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly, "agent-a");
        await using (McpClient client = await McpTestClient.ConnectAsync(factory, readToken))
        {
            CallToolResult result = await client.CallToolAsync("who_am_i", new Dictionary<string, object?>(), cancellationToken: ct);
            Assert.NotEqual(true, result.IsError);
            JsonElement content = result.StructuredContent!.Value;
            Assert.Equal(readUser.Id, content.GetProperty("userId").GetGuid());
            Assert.Equal(readUser.UserName, content.GetProperty("userName").GetString());
            Assert.Equal(readRow.Id, content.GetProperty("clientId").GetGuid());
            Assert.Equal("agent-a", content.GetProperty("clientName").GetString());
            Assert.Equal(["read"], content.GetProperty("scopes").EnumerateArray().Select(e => e.GetString()));
        }

        (string writeToken, User writeUser, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite, "agent-b");
        await using (McpClient client = await McpTestClient.ConnectAsync(factory, writeToken))
        {
            CallToolResult result = await client.CallToolAsync("who_am_i", new Dictionary<string, object?>(), cancellationToken: ct);
            Assert.NotEqual(true, result.IsError);
            JsonElement content = result.StructuredContent!.Value;
            Assert.Equal(writeUser.Id, content.GetProperty("userId").GetGuid());
            Assert.Equal(["read", "write"], content.GetProperty("scopes").EnumerateArray().Select(e => e.GetString()));
        }
    }

    [Fact]
    public async Task Mcp_offers_exactly_the_expected_tools()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        Assert.Equal(["add_source_bundle", "attach_media", "create_conclusion", "create_tree", "find_or_create_person", "get_media", "get_person", "link_entry_names", "search", "who_am_i"], tools.Select(t => t.Name).Order(StringComparer.Ordinal));

        foreach (McpClientTool tool in tools)
        {
            string text = tool.Description + JsonSerializer.Serialize(tool.ProtocolTool.InputSchema);
            foreach (string word in new[] { "claim", "record-person", "recordPerson", "promote", "stance", "confidence", "informant", "template", "fields" })
            {
                Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task Create_tree_advertises_the_fields_it_returns_as_its_output_schema()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        McpClientTool createTree = Assert.Single(tools, t => t.Name == "create_tree");
        JsonElement properties = createTree.ProtocolTool.OutputSchema!.Value.GetProperty("properties");
        Assert.Equal(
            ["batchId", "treeId", "version"],
            properties.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_bundle_tool_tells_an_agent_which_names_to_link_and_when_to_reuse_a_fact()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        McpClientTool bundle = Assert.Single(tools, t => t.Name == "add_source_bundle");
        foreach (string rule in new[] { "leave the name unlinked", "clear match", "do not disagree", "the facts and relationships are about" })
        {
            Assert.Contains(rule, bundle.Description, StringComparison.Ordinal);
        }

        JsonElement properties = bundle.ProtocolTool.InputSchema.GetProperty("properties");
        foreach (string property in new[] { "names", "facts", "relationships" })
        {
            Assert.True(properties.TryGetProperty(property, out _), property);
        }
    }
}