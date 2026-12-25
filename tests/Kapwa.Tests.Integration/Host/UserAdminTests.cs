using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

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
        JsonElement[] users = [.. list.GetProperty("results").EnumerateArray()];
        Assert.Equal(2, list.GetProperty("total").GetInt32());
        Assert.Equal([editor.Id, admin.Id], users.Select(u => u.GetProperty("id").GetGuid()));
        JsonElement adminRow = users.Single(u => u.GetProperty("id").GetGuid() == admin.Id);
        Assert.Equal("admin", adminRow.GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.String, adminRow.GetProperty("createdAt").ValueKind);
        Assert.Equal("editor", users.Single(u => u.GetProperty("id").GetGuid() == editor.Id).GetProperty("role").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SetRoleAsync(adminWeb, editor.Id, "viewer", ct)).StatusCode);
        Assert.Equal("viewer", (await WebTestClient.GetOkAsync(editorWeb, "/api/auth/me", ct)).GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await SetRoleAsync(adminWeb, editor.Id, "guest", ct)).StatusCode);
        Assert.Equal("guest", (await WebTestClient.GetOkAsync(editorWeb, "/api/auth/me", ct)).GetProperty("role").GetString());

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

    [Fact]
    public async Task The_list_searches_filters_counts_sorts_and_pages_users()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        Guid maria, gina, mark, ana, pedro;
        await using (AsyncServiceScope scope = factory.Services.CreateAsyncScope())
        {
            UserService service = scope.ServiceProvider.GetRequiredService<UserService>();
            maria = (await service.CreateAsync("Maria", ct, UserRole.Editor)).Id;
            gina = (await service.CreateAsync("Gina", ct, UserRole.Guest)).Id;
            mark = (await service.CreateAsync("mark_50%", ct, UserRole.Viewer)).Id;
            ana = (await service.CreateAsync("Ana", ct)).Id;
            pedro = (await service.CreateAsync("Pedro", ct)).Id;
        }

        using HttpClient web = await WebTestClient.SignedInAsync(factory, admin.Id);

        // Newest first by default, with every role counted.
        JsonElement all = await WebTestClient.GetOkAsync(web, "/api/admin/users", ct);
        Assert.Equal(6, all.GetProperty("total").GetInt32());
        Assert.Equal([pedro, ana, mark, gina, maria, admin.Id], Ids(all));
        Assert.Equal(new Dictionary<string, int> { ["none"] = 2, ["guest"] = 1, ["viewer"] = 1, ["editor"] = 1, ["admin"] = 1 }, RoleCounts(all));

        // Sorting: by name, by role with most access first, oldest first.
        Assert.Equal([ana, gina, maria, mark, pedro], (await IdsAsync(web, "sort=name", ct)).Where(id => id != admin.Id));
        Assert.Equal([admin.Id, maria, mark, gina, pedro, ana], await IdsAsync(web, "sort=role", ct));
        Assert.Equal([pedro, ana, gina, mark, maria, admin.Id], await IdsAsync(web, "sort=role&dir=desc", ct));
        Assert.Equal([admin.Id, maria, gina, mark, ana, pedro], await IdsAsync(web, "sort=created&dir=asc", ct));

        // Search ignores case and takes % and _ as themselves; role counts follow the search but not the role filter.
        JsonElement searched = await WebTestClient.GetOkAsync(web, "/api/admin/users?q=MAR&role=editor", ct);
        Assert.Equal([maria], Ids(searched));
        Assert.Equal(new Dictionary<string, int> { ["none"] = 0, ["guest"] = 0, ["viewer"] = 1, ["editor"] = 1, ["admin"] = 0 }, RoleCounts(searched));
        Assert.Equal([gina], await IdsAsync(web, "role=guest", ct));
        Assert.Equal([mark], await IdsAsync(web, "q=_50%25", ct));
        Assert.Equal([pedro, ana, admin.Id], await IdsAsync(web, "role=none,admin", ct));

        // Paging and 400s.
        JsonElement page2 = await WebTestClient.GetOkAsync(web, "/api/admin/users?pageSize=2&page=2", ct);
        Assert.Equal([mark, gina], Ids(page2));
        Assert.Equal(6, page2.GetProperty("total").GetInt32());
        foreach (string bad in new[] { "sort=added", "dir=up", "role=owner", "role=Admin", "page=0", "pageSize=500" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await web.GetAsync($"/api/admin/users?{bad}", ct)).StatusCode);
        }
    }

    private static Guid[] Ids(JsonElement list) => [.. list.GetProperty("results").EnumerateArray().Select(u => u.GetProperty("id").GetGuid())];

    private static async Task<Guid[]> IdsAsync(HttpClient web, string query, CancellationToken ct) =>
        Ids(await WebTestClient.GetOkAsync(web, $"/api/admin/users?{query}", ct));

    private static Dictionary<string, int> RoleCounts(JsonElement list) =>
        list.GetProperty("facets").GetProperty("role").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt32());

    private static Task<HttpResponseMessage> SetRoleAsync(HttpClient web, Guid userId, string role, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, $"/api/admin/users/{userId}/role", new { role }, ct);

    private static async Task<string?> CodeAsync(HttpResponseMessage response, HttpStatusCode status, CancellationToken ct)
    {
        Assert.Equal(status, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString();
    }
}
