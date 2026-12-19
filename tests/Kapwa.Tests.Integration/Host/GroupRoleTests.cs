using System.Net;
using System.Text.Json;

using Kapwa.Api.Auth;

using Microsoft.Extensions.Logging;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class GroupRoleTests(PostgresFixture postgres)
{
    private static readonly Dictionary<string, string?> GroupSettings = new()
    {
        ["Oidc:AdminGroup"] = "admins",
        ["Oidc:EditorGroup"] = "editors",
        ["Oidc:ViewerGroup"] = "viewers",
    };

    [Fact]
    public async Task Groups_set_the_role_at_each_sign_in_with_the_highest_winning()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString) { Settings = GroupSettings };

        Assert.Equal("editor", await RoleAfterSignInAsync(factory, "sub-a", "ana", ["editors", "viewers"], ct));
        Assert.Equal("admin", await RoleAfterSignInAsync(factory, "sub-a", "ana", ["editors", "viewers", "admins"], ct));
        Assert.Equal("none", await RoleAfterSignInAsync(factory, "sub-b", "ben", [], ct));

        await using McpClient mcp = await McpTestClient.ConnectAsync(
            factory, factory.JwtIssuer.IssueToken("mcp-c", clientId: "kapwa-mcp", groups: ["staff", "viewers"]));
        JsonElement me = await McpTestClient.CallOkAsync(mcp, "who_am_i", "{}", ct);
        Assert.Equal(
            ["Viewer"],
            await testDb.QueryStringsAsync(
                $"""SELECT "Role" FROM "Users" WHERE "Id" = '{me.GetProperty("userId").GetGuid()}'""", ct));
    }

    [Fact]
    public async Task A_group_sync_keeps_the_only_admin()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = new(connectionString) { Settings = GroupSettings, LoggerProvider = logs };

        Assert.Equal("admin", await RoleAfterSignInAsync(factory, "sub-a", "ana", ["admins"], ct));
        Assert.Equal("admin", await RoleAfterSignInAsync(factory, "sub-a", "ana", ["viewers"], ct));
        Assert.Equal("admin", await RoleAfterSignInAsync(factory, "sub-b", "ben", ["admins"], ct));
        Assert.Equal("viewer", await RoleAfterSignInAsync(factory, "sub-a", "ana", ["viewers"], ct));

        CapturingLoggerProvider.LogEntry warning = Assert.Single(
            logs.Entries, e => e.Category == typeof(ExternalLoginService).FullName && e.Level == LogLevel.Warning);
        Assert.Contains("ana", warning.Message, StringComparison.Ordinal);
    }

    // Signs the subject in through the callback with the given groups and gives the role the session reads.
    private static async Task<string?> RoleAfterSignInAsync(
        KapwaApiFactory factory, string subject, string name, string[] groups, CancellationToken ct)
    {
        using HttpClient web = await WebTestClient.ExternallySignedInAsync(factory, subject, name, groups);
        Assert.Equal(HttpStatusCode.Found, (await web.GetAsync("/api/auth/callback", ct)).StatusCode);
        return (await WebTestClient.GetOkAsync(web, "/api/auth/me", ct)).GetProperty("role").GetString();
    }
}
