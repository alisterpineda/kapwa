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

    private static WebApplicationFactoryClientOptions Options() => new() { AllowAutoRedirect = false, HandleCookies = true };
}