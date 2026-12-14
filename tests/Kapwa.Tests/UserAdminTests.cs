using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class UserAdminTests(PostgresFixture postgres)
{
    [Fact]
    public async Task An_admin_sets_roles_but_never_takes_the_last_admin_away()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Assert.Equal(HttpStatusCode.Forbidden, (await editorWeb.GetAsync("/api/admin/users", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(editorWeb, HttpMethod.Put, $"/api/admin/users/{admin.Id}/role", new { role = "viewer" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/users", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync($"/api/admin/users/{admin.Id}/role", new { role = "viewer" }, ct)).StatusCode);

        JsonElement list = await WebTestClient.GetOkAsync(adminWeb, "/api/admin/users", ct);
        Assert.False(list.GetProperty("rolesFromGroups").GetBoolean());
        JsonElement[] users = [.. list.GetProperty("users").EnumerateArray()];
        Assert.Equal(2, users.Length);
        Assert.Equal(users.Select(u => u.GetProperty("userName").GetString()).Order(StringComparer.Ordinal), users.Select(u => u.GetProperty("userName").GetString()));
        JsonElement adminRow = users.Single(u => u.GetProperty("id").GetGuid() == admin.Id);
        Assert.Equal("admin", adminRow.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.String, adminRow.GetProperty("createdAt").ValueKind);
        Assert.Equal("editor", users.Single(u => u.GetProperty("id").GetGuid() == editor.Id).GetProperty("role").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SetRoleAsync(adminWeb, editor.Id, "viewer", ct)).StatusCode);
        Assert.Equal("viewer", (await WebTestClient.GetOkAsync(editorWeb, "/api/auth/me", ct)).GetProperty("role").GetString());

        Assert.Equal("last_admin", await CodeAsync(await SetRoleAsync(adminWeb, admin.Id, "editor", ct), HttpStatusCode.BadRequest, ct));
        Assert.Equal("invalid_role", await CodeAsync(await SetRoleAsync(adminWeb, editor.Id, "Admin", ct), HttpStatusCode.BadRequest, ct));
        Assert.Equal(HttpStatusCode.NoContent, (await SetRoleAsync(adminWeb, editor.Id, "admin", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SetRoleAsync(adminWeb, admin.Id, "editor", ct)).StatusCode);

        // E is the admin now.
        Assert.Equal("record_not_found", await CodeAsync(await SetRoleAsync(editorWeb, Guid.NewGuid(), "viewer", ct), HttpStatusCode.NotFound, ct));
    }

    [Fact]
    public async Task With_groups_configured_roles_are_read_only()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString)
        {
            Settings = new Dictionary<string, string?> { ["Oidc:AdminGroup"] = "admins" },
        };
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);

        Assert.True((await WebTestClient.GetOkAsync(adminWeb, "/api/admin/users", ct)).GetProperty("rolesFromGroups").GetBoolean());
        Assert.Equal("roles_from_groups", await CodeAsync(await SetRoleAsync(adminWeb, admin.Id, "viewer", ct), HttpStatusCode.BadRequest, ct));
    }

    private static Task<HttpResponseMessage> SetRoleAsync(HttpClient web, Guid userId, string role, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/admin/users/{userId}/role", new { role }, ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response, HttpStatusCode status, CancellationToken ct)
    {
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();
    }
}
