using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests;

public static class WebTestClient
{
    public static HttpClient Anonymous(WebApplicationFactory<Program> factory) => factory.CreateClient(Options());

    public static async Task<HttpClient> SignedInAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        HttpClient client = factory.CreateClient(Options());
        HttpResponseMessage response = await client.GetAsync($"/test/sign-in?userId={userId}", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return client;
    }

    // A client holding the short-lived cookie the identity provider's sign-in leaves, as if the provider had just returned.
    public static async Task<HttpClient> ExternallySignedInAsync(WebApplicationFactory<Program> factory, string subject, string? name)
    {
        HttpClient client = factory.CreateClient(Options());
        HttpResponseMessage response = await client.GetAsync(
            $"/test/external-sign-in?sub={Uri.EscapeDataString(subject)}&name={Uri.EscapeDataString(name ?? "")}",
            TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return client;
    }

    public static async Task<JsonElement> GetOkAsync(HttpClient web, string url, CancellationToken ct)
    {
        HttpResponseMessage response = await web.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    // The value a response sets for the named cookie, as sent, without its attributes.
    public static string SetCookieValue(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie")
            .Select(c => c.Split(';')[0])
            .Single(c => c.StartsWith($"{name}=", StringComparison.Ordinal))[(name.Length + 1)..];

    private static WebApplicationFactoryClientOptions Options() => new() { AllowAutoRedirect = false, HandleCookies = true };
}