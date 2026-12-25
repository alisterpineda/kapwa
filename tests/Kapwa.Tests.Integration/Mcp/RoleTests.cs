using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol;
using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class RoleTests(PostgresFixture postgres)
{

    [Fact]
    public async Task Each_role_sees_and_calls_only_the_tools_it_may()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        // An admin first, so no token check below makes its user admin.
        await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (string editorToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (string viewerToken, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (string guestToken, _) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        (string noneToken, _) = await TestTokens.MintAsync(factory, role: UserRole.None);

        await using McpClient editor = await McpTestClient.ConnectAsync(factory, editorToken);
        await using McpClient viewerClient = await McpTestClient.ConnectAsync(factory, viewerToken);
        await using McpClient guest = await McpTestClient.ConnectAsync(factory, guestToken);
        await using McpClient none = await McpTestClient.ConnectAsync(factory, noneToken);

        Assert.Equal(34, (await editor.ListToolsAsync(cancellationToken: ct)).Count);
        string[] readTools =
        [
            "find_memos", "get_citation", "get_kinship", "get_media", "get_memo", "get_people", "get_place", "get_source",
            "search", "who_am_i",
        ];
        Assert.Equal(readTools.Append("find_issues").Order(StringComparer.Ordinal), await ToolNamesAsync(viewerClient));
        Assert.Equal(readTools, await ToolNamesAsync(guest));
        Assert.Equal(["who_am_i"], await ToolNamesAsync(none));

        Assert.Equal("editor", await RoleAsync(editor));
        Assert.Equal("viewer", await RoleAsync(viewerClient));
        Assert.Equal("guest", await RoleAsync(guest));
        Assert.Equal("none", await RoleAsync(none));

        await McpTestClient.SearchAsync(viewerClient, """{"kind": "person", "query": "Alagon"}""", ct);
        await Assert.ThrowsAnyAsync<McpException>(() =>
            McpTestClient.CallJsonAsync(viewerClient, "create_person", """{"nameAsWritten": "Antonio Alagon"}""", ct));
        await Assert.ThrowsAnyAsync<McpException>(() =>
            McpTestClient.CallJsonAsync(guest, "create_person", """{"nameAsWritten": "Antonio Alagon"}""", ct));
        Assert.Equal(0, await testDb.CountAsync("""SELECT count(*) FROM "Persons" """, ct));
        await Assert.ThrowsAnyAsync<McpException>(() =>
            McpTestClient.CallJsonAsync(viewerClient, "delete_citation", $$$"""{"citationId": "{{{Guid.NewGuid()}}}"}""", ct));

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Users.Where(u => u.Id == viewer.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.None), ct);
        }

        await Assert.ThrowsAnyAsync<McpException>(() =>
            McpTestClient.CallJsonAsync(viewerClient, "search", """{"searches": [{"kind": "person", "query": "Alagon"}]}""", ct));

        async Task<string[]> ToolNamesAsync(McpClient client) =>
            [.. (await client.ListToolsAsync(cancellationToken: ct)).Select(t => t.Name).Order(StringComparer.Ordinal)];

        async Task<string?> RoleAsync(McpClient client)
        {
            JsonElement me = await McpTestClient.CallOkAsync(client, "who_am_i", "{}", ct);
            return me.GetProperty("role").GetString();
        }
    }
}
