using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class RoleTests(PostgresFixture postgres)
{
    [Fact]
    public async Task A_role_changed_in_the_database_applies_to_the_next_request_of_the_same_session()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);

        using HttpClient client = await WebTestClient.SignedInAsync(factory, user.Id);
        JsonElement before = await WebTestClient.GetOkAsync(client, "/api/auth/me", ct);
        Assert.Equal("viewer", before.GetProperty("role").GetString());

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Admin), ct);
        }

        HttpResponseMessage response = await client.GetAsync("/api/auth/me", ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement after = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(ct));
        Assert.Equal("admin", after.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Each_role_reads_and_writes_the_tree_as_far_as_it_may()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (_, User guest) = await TestTokens.MintAsync(factory, role: UserRole.Guest);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);

        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient guestWeb = await WebTestClient.SignedInAsync(factory, guest.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid personId = await WebTestClient.CreateAsync(editorWeb, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        Guid sourceId = await WebTestClient.CreateAsync(editorWeb, "/api/sources", new { title = "Photo of Ana Reyes" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(editorWeb, sourceId, null, TestImages.Jpeg(200, 100), "ana.jpg", ct);

        string person = $"/api/persons/{personId}";
        foreach (HttpClient reader in new[] { adminWeb, editorWeb, viewerWeb, guestWeb })
        {
            Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(person, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"/api/media/{fileId}", ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await noneWeb.GetAsync(person, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noneWeb.GetAsync($"/api/media/{fileId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(person, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/media/{fileId}", ct)).StatusCode);

        var body = new { sex = "female" };
        foreach (HttpClient writer in new[] { adminWeb, editorWeb })
        {
            HttpResponseMessage saved = await WebTestClient.SendJsonAsync(writer, HttpMethod.Put, person, body, ct);
            Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);
        }

        foreach (HttpClient refused in new[] { viewerWeb, guestWeb, noneWeb })
        {
            HttpResponseMessage response = await WebTestClient.SendJsonAsync(refused, HttpMethod.Put, person, body, ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            HttpResponseMessage created = await WebTestClient.SendJsonAsync(refused, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Nobody" }, ct);
            Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
        }

        HttpResponseMessage anonymousWrite = await anonymous.PutAsJsonAsync(person, body, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousWrite.StatusCode);
    }
}
