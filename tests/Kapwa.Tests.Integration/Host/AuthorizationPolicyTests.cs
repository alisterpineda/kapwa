using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class AuthorizationPolicyTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Every_endpoint_states_who_may_call_it_and_anything_else_needs_a_session()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        // The first request starts the host.
        HttpResponseMessage health = await anonymous.GetAsync("/health", ct);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        RouteEndpoint[] endpoints = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();
        string[] unstated = endpoints
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => e.RoutePattern.RawText ?? e.DisplayName ?? "?")
            .ToArray();
        Assert.Empty(unstated);

        AuthorizationPolicy? fallback = factory.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value.FallbackPolicy;
        Assert.NotNull(fallback);
        Assert.Contains(fallback.Requirements, r => r is DenyAnonymousAuthorizationRequirement);

        HttpResponseMessage unknown = await anonymous.GetAsync("/api/nope", ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        JsonElement body = JsonSerializer.Deserialize<JsonElement>(await unknown.Content.ReadAsStringAsync(ct));
        Assert.Equal("not_found", body.GetProperty("code").GetString());

        HttpResponseMessage login = await anonymous.GetAsync("/api/auth/login", ct);
        Assert.NotEqual(HttpStatusCode.Unauthorized, login.StatusCode);

        using HttpRequestMessage patch = new(HttpMethod.Patch, $"/api/persons/{Guid.NewGuid()}");
        HttpResponseMessage refused = await anonymous.SendAsync(patch, ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Null(refused.Headers.Location);
    }
}
