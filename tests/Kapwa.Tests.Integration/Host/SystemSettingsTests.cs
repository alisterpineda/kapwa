using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Tests.Integration.Support;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class SystemSettingsTests(PostgresFixture postgres)
{
    [Fact]
    public async Task The_site_name_is_unset_until_an_admin_sets_it_and_anyone_reads_the_name_shown()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User editor) = await TestTokens.MintAsync(factory, role: UserRole.Editor);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient editorWeb = await WebTestClient.SignedInAsync(factory, editor.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        async Task<string?> SiteNameAsync() =>
            (await anonymous.GetFromJsonAsync<JsonElement>("/api/site", ct)).GetProperty("siteName").GetString();
        async Task<string?> SetNameAsync() =>
            (await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/system", ct)).GetProperty("siteName").GetString();

        // Nothing stored yet: unset, and the default shows.
        Assert.Null(await SetNameAsync());
        Assert.Equal("Kapwa", await SiteNameAsync());

        // An admin also reads the name that shows while none is set, and the longest name taken.
        JsonElement system = await adminWeb.GetFromJsonAsync<JsonElement>("/api/admin/system", ct);
        Assert.Equal("Kapwa", system.GetProperty("defaultSiteName").GetString());
        Assert.Equal(60, system.GetProperty("siteNameMax").GetInt32());

        // The name is stored without the spaces around it.
        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, new { siteName = "  The Reyes Family " }, ct)).StatusCode);
        Assert.Equal("The Reyes Family", await SetNameAsync());
        Assert.Equal("The Reyes Family", await SiteNameAsync());

        // Anyone reads only the name.
        JsonElement site = await anonymous.GetFromJsonAsync<JsonElement>("/api/site", ct);
        Assert.Equal(["siteName"], site.EnumerateObject().Select(p => p.Name));

        // An overlong name is refused and stores nothing.
        HttpResponseMessage refused = await Put(adminWeb, new { siteName = new string('a', 61) }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("invalid_text", (await refused.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        Assert.Equal("The Reyes Family", await SetNameAsync());

        // A null, a missing, an empty or a blank name unsets it.
        foreach (object body in new object[] { new { siteName = (string?)null }, new { }, new { siteName = "" }, new { siteName = "   " } })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, new { siteName = "The Reyes Family" }, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, body, ct)).StatusCode);
            Assert.Null(await SetNameAsync());
            Assert.Equal("Kapwa", await SiteNameAsync());
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Put(adminWeb, new { siteName = "The Reyes Family" }, ct)).StatusCode);

        // An editor is forbidden and a visitor is unauthorised.
        Assert.Equal(HttpStatusCode.Forbidden, (await editorWeb.GetAsync("/api/admin/system", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/system", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(editorWeb, new { siteName = "Mine" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync("/api/admin/system", new { siteName = "Mine" }, ct)).StatusCode);
        Assert.Equal("The Reyes Family", await SiteNameAsync());
    }

    private static Task<HttpResponseMessage> Put(HttpClient web, object body, CancellationToken ct) =>
        WebTestClient.SendJsonAsync(web, HttpMethod.Put, "/api/admin/system", body, ct);
}
