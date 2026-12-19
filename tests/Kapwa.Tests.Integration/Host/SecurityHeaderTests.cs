using System.Net;

using Kapwa.Api.Security;
using Kapwa.Core.Model;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class SecurityHeaderTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Every_response_refuses_framing_and_a_stored_file_keeps_its_own_policy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        foreach (string url in new[] { "/api/access", "/health", "/api/nothing-here" })
        {
            HttpResponseMessage response = await anonymous.GetAsync(url, ct);
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        }

        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, editor.Id);
        (Guid sourceId, Guid[] holdings) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);
        Guid image = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], TestImages.Png(), "a.png", ct);
        Guid document = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], "%PDF-1.7 letter"u8.ToArray(), "letter.pdf", ct);

        foreach ((Guid mediaId, string policy) in new[] { (image, "default-src 'none'"), (document, "default-src 'none'; sandbox allow-downloads") })
        {
            HttpResponseMessage response = await web.GetAsync($"/api/media/{mediaId}", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal(policy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        }
    }

    [Fact]
    public async Task Every_response_tells_search_engines_not_to_index_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = new();
        await webRoot.WriteAsync("index.html", "<html><body><app-root></app-root></body></html>", ct);
        await webRoot.WriteAsync("app.js", "console.log('kapwa');", ct);

        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        await using WebApplicationFactory<Program> hosted = factory.WithWebHostBuilder(b => b.UseWebRoot(webRoot.Path));
        using HttpClient anonymous = WebTestClient.Anonymous(hosted);

        // Public access is off, so /api/persons is a 401.
        foreach (string url in new[] { "/api/access", "/health", "/api/nothing-here", "/persons/abc", "/app.js", "/api/persons" })
        {
            HttpResponseMessage response = await anonymous.GetAsync(url, ct);
            Assert.Equal("noindex, nofollow", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/persons", ct)).StatusCode);

        (_, User editor) = await TestTokens.MintAsync(factory);
        using HttpClient web = await WebTestClient.SignedInAsync(hosted, editor.Id);
        (Guid sourceId, Guid[] holdings) = await Rest.MediaTests.CreateSourceAsync(web, ["Archive A"], ct);
        Guid image = await TestMedia.UploadToSourceAsync(web, sourceId, holdings[0], TestImages.Png(), "a.png", ct);
        HttpResponseMessage media = await web.GetAsync($"/api/media/{image}", ct);
        Assert.Equal(HttpStatusCode.OK, media.StatusCode);
        Assert.Equal("noindex, nofollow", Assert.Single(media.Headers.GetValues("X-Robots-Tag")));

        await using KapwaApiFactory limited = new(await postgres.CreateEmptyDatabaseAsync())
        {
            Settings = new Dictionary<string, string?> { [RateLimits.VisitorPermitLimitSetting] = "1" },
        };
        using HttpClient visitor = WebTestClient.Anonymous(limited);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/api/access", ct)).StatusCode);
        HttpResponseMessage refused = await visitor.GetAsync("/api/access", ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("noindex, nofollow", Assert.Single(refused.Headers.GetValues("X-Robots-Tag")));
    }

    [Fact]
    public async Task Robots_txt_asks_every_crawler_to_stay_out_with_public_access_on_or_off()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = new();
        const string marker = "kapwa-robots-marker";
        await webRoot.WriteAsync("index.html", $"<html><body>{marker}</body></html>", ct);

        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        await using WebApplicationFactory<Program> hosted = factory.WithWebHostBuilder(b => b.UseWebRoot(webRoot.Path));
        using HttpClient anonymous = WebTestClient.Anonymous(hosted);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(hosted, admin.Id);

        async Task AssertDisallowAllAsync()
        {
            HttpResponseMessage response = await anonymous.GetAsync("/robots.txt", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
            string body = await response.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(marker, body);
            Assert.Equal(["User-agent: *", "Disallow: /"], body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        await AssertDisallowAllAsync();
        Assert.Equal(HttpStatusCode.NoContent,
            (await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct)).StatusCode);
        await AssertDisallowAllAsync();
    }

    [Fact]
    public async Task Hsts_is_sent_over_https_outside_development_only()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> production = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));

        async Task<HttpResponseMessage> GetAccessAsync(WebApplicationFactory<Program> host, string baseAddress)
        {
            using HttpClient client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(baseAddress) });
            HttpResponseMessage response = await client.GetAsync("/api/access", ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return response;
        }

        HttpResponseMessage secure = await GetAccessAsync(production, "https://kapwa.test");
        Assert.Equal("max-age=2592000", Assert.Single(secure.Headers.GetValues("Strict-Transport-Security")));

        Assert.False((await GetAccessAsync(production, "http://kapwa.test")).Headers.Contains("Strict-Transport-Security"));
        Assert.False((await GetAccessAsync(production, "https://localhost")).Headers.Contains("Strict-Transport-Security"));
        Assert.False((await GetAccessAsync(factory, "https://kapwa.test")).Headers.Contains("Strict-Transport-Security"));
    }
}