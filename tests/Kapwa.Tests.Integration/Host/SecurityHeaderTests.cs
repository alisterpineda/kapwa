using System.Net;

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