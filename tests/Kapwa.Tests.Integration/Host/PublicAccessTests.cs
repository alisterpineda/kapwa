using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

using Kapwa.Core;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class PublicAccessTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Public_access_opens_every_read_to_visitors_and_users_without_a_role_and_no_write()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Guid personId = await WebTestClient.CreateAsync(editorWeb, "/api/persons", new { nameAsWritten = "Ana Reyes" }, ct);
        // With no dates at all she would derive as living, and a visitor would read her masked and without her photo.
        Assert.Equal(HttpStatusCode.OK, (await WebTestClient.SendJsonAsync(editorWeb, HttpMethod.Post, $"/api/persons/{personId}/facts", new { type = "death" }, ct)).StatusCode);
        Guid sourceId = await WebTestClient.CreateAsync(editorWeb, "/api/sources", new { title = "Photo of Ana Reyes" }, ct);
        Guid fileId = await TestMedia.UploadToSourceAsync(editorWeb, sourceId, null, TestImages.Jpeg(2000, 1500), "ana.jpg", ct);
        byte[] photo = TestImages.Jpeg(256, 256);
        string photoKey = Convert.ToHexStringLower(SHA256.HashData(photo));
        Assert.Equal(HttpStatusCode.OK, (await TestMedia.PhotoFormAsync(editorWeb, personId, photo, fileId, null, (0, 0, 1, 1), ct)).StatusCode);

        string[] reads =
        [
            $"/api/persons/{personId}",
            "/api/search?q=ana",
            $"/api/media/{fileId}",
            $"/api/persons/{personId}/pedigree",
            $"/api/persons/{personId}/photo/{photoKey}",
        ];

        // Off: the refusals stand, and anyone can read that it is off.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{personId}", ct)).StatusCode);
        Assert.False((await anonymous.GetFromJsonAsync<JsonElement>("/api/access", ct)).GetProperty("publicAccess").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(editorWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        Assert.True((await anonymous.GetFromJsonAsync<JsonElement>("/api/access", ct)).GetProperty("publicAccess").GetBoolean());
        // Visitors' source files are off by default; the file read below needs them on.
        Assert.Equal(HttpStatusCode.NoContent, (await LivingSettings.PutLivingAsync(adminWeb, LivingSettings.Audience("masked", sourceFiles: true), LivingSettings.Audience("visible"), ct)).StatusCode);

        // On: every read answers a visitor and a user without a role, and no write does.
        foreach (HttpClient reader in new[] { anonymous, noneWeb })
        {
            foreach (string url in reads)
            {
                Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(url, ct)).StatusCode);
            }
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/api/persons", new { nameAsWritten = "Eve" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(noneWeb, HttpMethod.Post, "/api/persons", new { nameAsWritten = "Eve" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/admin/access", new { publicAccess = false }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await WebTestClient.SendJsonAsync(noneWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = false }, ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = false }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/persons/{personId}", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noneWeb.GetAsync($"/api/persons/{personId}", ct)).StatusCode);

        await using AsyncServiceScope scope = factory.Services.CreateAsyncScope();
        Assert.Equal(3, await scope.ServiceProvider.GetRequiredService<KapwaDbContext>().AuditEntries
            .CountAsync(a => a.RecordType == "instance_setting", ct));
    }
}
