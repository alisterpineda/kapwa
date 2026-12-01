using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests;

public class McpCreateTreeTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Create_tree_over_mcp_with_a_token_creates_the_tree_and_its_audit_row()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, User user, AccessToken row) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite, "agent-a");
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        string name = $"tree-{Guid.NewGuid()}";

        CallToolResult result = await client.CallToolAsync("create_tree", new Dictionary<string, object?> { ["name"] = name }, cancellationToken: ct);

        Assert.NotEqual(true, result.IsError);
        JsonElement content = result.StructuredContent!.Value;
        Guid treeId = content.GetProperty("treeId").GetGuid();
        Guid batchId = content.GetProperty("batchId").GetGuid();
        Assert.Equal(1, content.GetProperty("version").GetInt32());

        using IServiceScope scope = factory.Services.CreateScope();
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        Tree tree = await db.Trees.SingleAsync(ct);
        Assert.Equal(name, tree.Name);
        Assert.Equal(1, tree.Version);
        Assert.Equal(user.Id, tree.OwnerUserId);

        AuditEntry audit = await db.AuditEntries.SingleAsync(ct);
        Assert.Equal(AuditOperationType.Create, audit.OperationType);
        Assert.Equal(batchId, audit.BatchId);
        Assert.Equal(1, audit.VersionAfter);
        Assert.Equal(user.Id, audit.ActorUserId);
        Assert.Equal(row.Id, audit.ClientId);
        Assert.Equal("agent-a", audit.ClientName);
        Assert.Null(audit.Before);
        Assert.Contains(name, audit.After);

        Assert.Equal(1, await testDb.CountTreesNamedAsync(name, ct));
    }

    [Fact]
    public async Task Replaying_create_tree_with_the_same_idempotency_key_returns_the_original_response_without_a_second_tree()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string token, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        string name = $"tree-{Guid.NewGuid()}";
        string otherName = $"tree-{Guid.NewGuid()}";
        string key = $"key-{Guid.NewGuid()}";

        Task<CallToolResult> Call(string treeName, string? idempotencyKey) => client.CallToolAsync(
            "create_tree",
            new Dictionary<string, object?> { ["name"] = treeName, ["idempotencyKey"] = idempotencyKey },
            cancellationToken: ct).AsTask();

        CallToolResult first = await Call(name, key);
        CallToolResult second = await Call(name, key);

        Assert.NotEqual(true, first.IsError);
        Assert.NotEqual(true, second.IsError);
        foreach (string property in new[] { "treeId", "batchId", "version" })
        {
            Assert.Equal(
                first.StructuredContent!.Value.GetProperty(property).ToString(),
                second.StructuredContent!.Value.GetProperty(property).ToString());
        }

        Assert.Equal(1, await testDb.CountTreesNamedAsync(name, ct));

        CallToolResult conflict = await Call(otherName, key);
        Assert.True(conflict.IsError);
        Assert.StartsWith("idempotency_conflict", Assert.IsType<TextContentBlock>(Assert.Single(conflict.Content)).Text);
        Assert.Equal(0, await testDb.CountTreesNamedAsync(otherName, ct));

        CallToolResult withoutKey = await Call(name, null);
        Assert.NotEqual(true, withoutKey.IsError);
        Assert.Equal(2, await testDb.CountTreesNamedAsync(name, ct));
    }

    [Fact]
    public async Task Create_tree_with_a_read_only_token_is_refused_and_writes_nothing()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        (string readOnlyToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadOnly);
        (string readWriteToken, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        string name = $"tree-{Guid.NewGuid()}";
        Dictionary<string, object?> arguments = new() { ["name"] = name };

        await using McpClient readOnlyClient = await McpTestClient.ConnectAsync(factory, readOnlyToken);
        CallToolResult refused = await readOnlyClient.CallToolAsync("create_tree", arguments, cancellationToken: ct);

        Assert.True(refused.IsError);
        Assert.StartsWith("forbidden_scope", Assert.IsType<TextContentBlock>(Assert.Single(refused.Content)).Text);
        Assert.Equal(0, await testDb.CountTreesNamedAsync(name, ct));

        await using McpClient readWriteClient = await McpTestClient.ConnectAsync(factory, readWriteToken);
        CallToolResult created = await readWriteClient.CallToolAsync("create_tree", arguments, cancellationToken: ct);

        Assert.NotEqual(true, created.IsError);
        Assert.Equal(1, await testDb.CountTreesNamedAsync(name, ct));
    }
}