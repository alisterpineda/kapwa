using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

public static class WebTestClient
{
    public static HttpClient Anonymous(WebApplicationFactory<Program> factory, string baseAddress = "http://localhost") =>
        factory.CreateClient(Options(baseAddress));

    // A client whose requests arrive from the given address, keeping cookies as the other clients do.
    public static HttpClient FromPeer(WebApplicationFactory<Program> factory, string peer, string baseAddress = "http://localhost")
    {
        IPAddress address = IPAddress.Parse(peer);
        HttpMessageHandler server = factory.Server.CreateHandler(context => context.Connection.RemoteIpAddress = address);
        return new HttpClient(new CookieContainerHandler { InnerHandler = server }) { BaseAddress = new Uri(baseAddress) };
    }

    public static async Task<HttpClient> SignedInAsync(
        WebApplicationFactory<Program> factory, Guid userId, string baseAddress = "http://localhost")
    {
        HttpClient client = factory.CreateClient(Options(baseAddress));
        HttpResponseMessage response = await client.GetAsync($"/test/sign-in?userId={userId}", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return client;
    }

    // Signs in and gives the Cookie header that carries the session, for a connection that is not an HttpClient.
    public static async Task<string> SessionCookieAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using HttpClient client = factory.CreateClient(new() { AllowAutoRedirect = false, HandleCookies = false });
        HttpResponseMessage response = await client.GetAsync($"/test/sign-in?userId={userId}", TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }

    // A client holding the short-lived cookie the identity provider's sign-in leaves, as if the provider had just returned.
    public static async Task<HttpClient> ExternallySignedInAsync(
        WebApplicationFactory<Program> factory, string subject, string? name, IReadOnlyCollection<string>? groups = null,
        string? fullName = null)
    {
        HttpClient client = factory.CreateClient(Options());
        HttpResponseMessage response = await client.GetAsync(
            $"/test/external-sign-in?sub={Uri.EscapeDataString(subject)}&name={Uri.EscapeDataString(name ?? "")}"
                + $"&groups={Uri.EscapeDataString(string.Join(',', groups ?? []))}"
                + $"&fullName={Uri.EscapeDataString(fullName ?? "")}",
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

    // Posts a new record and gives the ID the answer carries.
    public static async Task<Guid> CreateAsync(HttpClient web, string url, object body, CancellationToken ct)
    {
        HttpResponseMessage response = await SendJsonAsync(web, HttpMethod.Post, url, body, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    // Saves a citation, of the source with the ID given or of a new one, and gives both IDs.
    public static async Task<(Guid Id, Guid SourceId)> SaveCitationAsync(HttpClient web, object source, object citation, CancellationToken ct)
    {
        HttpResponseMessage created = await SendJsonAsync(web, HttpMethod.Post, "/api/citations", source is Guid sourceId ? new { sourceId, citation } : new { source, citation }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        JsonElement body = await created.Content.ReadFromJsonAsync<JsonElement>(ct);
        return (body.GetProperty("citationId").GetGuid(), body.GetProperty("sourceId").GetGuid());
    }

    // Sends a write as the page does: the antiforgery token that /api/auth/me issues goes back in the header.
    public static Task<HttpResponseMessage> SendJsonAsync(HttpClient web, HttpMethod method, string url, object? body, CancellationToken ct) =>
        SendAsync(web, method, url, body is null ? null : JsonContent.Create(body), withToken: true, ct);

    // Sends a write with any body. Without the token it is the request of a page that never asked for one.
    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient web, HttpMethod method, string url, HttpContent? content, bool withToken, CancellationToken ct)
    {
        HttpResponseMessage me = await web.GetAsync("/api/auth/me", ct);
        me.EnsureSuccessStatusCode();

        using HttpRequestMessage request = new(method, url);
        if (withToken)
        {
            request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(SetCookieValue(me, "XSRF-TOKEN")));
        }

        request.Content = content;
        return await web.SendAsync(request, ct);
    }

    // Sends the bytes as the page does: the file is the request body and the antiforgery token goes in the header.
    public static Task<HttpResponseMessage> SendBytesAsync(
        HttpClient web, string url, byte[] bytes, string contentType, bool withToken, CancellationToken ct)
    {
        ByteArrayContent content = new(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return SendAsync(web, HttpMethod.Post, url, content, withToken, ct);
    }

    // The value a response sets for the named cookie, as sent, without its attributes.
    public static string SetCookieValue(HttpResponseMessage response, string name) =>
        response.Headers.GetValues("Set-Cookie")
            .Select(c => c.Split(';')[0])
            .Single(c => c.StartsWith($"{name}=", StringComparison.Ordinal))[(name.Length + 1)..];

    private static WebApplicationFactoryClientOptions Options(string baseAddress = "http://localhost") =>
        new() { AllowAutoRedirect = false, HandleCookies = true, BaseAddress = new Uri(baseAddress) };
}