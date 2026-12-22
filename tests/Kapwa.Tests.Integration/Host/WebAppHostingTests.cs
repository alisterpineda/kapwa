using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class WebAppHostingTests(PostgresFixture postgres)
{
    private const string Marker = "kapwa-built-app-marker";

    [Fact]
    public async Task Unknown_api_paths_are_404_and_every_other_path_gets_the_app()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using TestWebRoot webRoot = new();
        await webRoot.WriteAsync("index.html", $"<html><body><app-root>{Marker}</app-root></body></html>", ct);
        await webRoot.WriteAsync("app.js", "console.log('kapwa');", ct);

        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = factory.WithWebHostBuilder(b => b.UseWebRoot(webRoot.Path));
        using HttpClient client = hosted.CreateClient();

        HttpResponseMessage page = await client.GetAsync("/trees/abc/persons/def", ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains(Marker, await page.Content.ReadAsStringAsync(ct));
        Assert.Contains("no-cache", page.Headers.CacheControl?.ToString());

        // An open tab asks for this address to find out that a newer build is served.
        HttpResponseMessage root = await client.GetAsync("/", ct);
        Assert.Contains(Marker, await root.Content.ReadAsStringAsync(ct));
        Assert.Contains("no-cache", root.Headers.CacheControl?.ToString());

        HttpResponseMessage script = await client.GetAsync("/app.js", ct);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Contains("console.log", await script.Content.ReadAsStringAsync(ct));

        HttpResponseMessage unknown = await client.GetAsync("/api/nope", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        string unknownBody = await unknown.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain(Marker, unknownBody);
        Assert.Equal("not_found", JsonDocument.Parse(unknownBody).RootElement.GetProperty("code").GetString());

        HttpResponseMessage posted = await client.PostAsync("/api/nope", null, ct);
        Assert.NotEqual(HttpStatusCode.OK, posted.StatusCode);
        Assert.DoesNotContain(Marker, await posted.Content.ReadAsStringAsync(ct));

        HttpResponseMessage logout = await client.PostAsync("/api/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, logout.StatusCode);

        HttpResponseMessage setup = await client.PostAsJsonAsync("/api/setup", new { }, ct);
        Assert.Equal(HttpStatusCode.NotFound, setup.StatusCode);
        Assert.Equal("not_found", (await setup.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());

        HttpResponseMessage health = await client.GetAsync("/health", ct);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync(ct));
    }

    [Fact]
    public async Task The_app_icons_are_served_to_anyone_at_their_stated_sizes()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        await using WebApplicationFactory<Program> hosted = WebPublicFolder.ServedBy(factory);
        using HttpClient anonymous = WebTestClient.Anonymous(hosted);

        Assert.Equal("192x192", await WebPublicFolder.PngSizeAsync(anonymous, "/icon-192.png", ct));
        Assert.Equal("512x512", await WebPublicFolder.PngSizeAsync(anonymous, "/icon-512.png", ct));
        Assert.Equal("512x512", await WebPublicFolder.PngSizeAsync(anonymous, "/icon-maskable-512.png", ct));
    }
}
