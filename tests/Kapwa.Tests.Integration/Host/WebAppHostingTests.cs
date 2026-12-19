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
        string webRoot = Path.Combine(Path.GetTempPath(), "kapwa-webroot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(webRoot);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot, "index.html"), $"<html><body><app-root>{Marker}</app-root></body></html>", ct);
            await File.WriteAllTextAsync(Path.Combine(webRoot, "app.js"), "console.log('kapwa');", ct);

            await using KapwaApiFactory factory = new(postgres.ConnectionString);
            await using WebApplicationFactory<Program> hosted = factory.WithWebHostBuilder(b => b.UseWebRoot(webRoot));
            using HttpClient client = hosted.CreateClient();

            HttpResponseMessage page = await client.GetAsync("/trees/abc/persons/def", ct);
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Contains(Marker, await page.Content.ReadAsStringAsync(ct));
            Assert.Contains("no-cache", page.Headers.CacheControl?.ToString());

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
        finally
        {
            Directory.Delete(webRoot, recursive: true);
        }
    }
}