using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;

using Kapwa.Api.Auth;
using Kapwa.Core;
using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using Claim = System.Security.Claims.Claim;

namespace Kapwa.Tests;

public partial class RestReadOnlyTests(PostgresFixture postgres)
{
    private static readonly string[] ExpectedReads =
    [
        "api/persons/{personId:guid}",
        "api/persons/{personId:guid}/pedigree",
        "api/citations/{citationId:guid}",
        "api/places/{placeId:guid}",
        "api/sources/{sourceId:guid}",
        "api/search",
        "api/citations",
        "api/persons",
        "api/media/{mediaId:guid}",
        "api/auth/me",
    ];

    [Fact]
    public async Task Every_rest_write_carries_the_antiforgery_gate()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        RouteEndpoint[] endpoints = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.TrimStart('/').StartsWith("api/", StringComparison.Ordinal)
                && !e.RoutePattern.RawText!.Contains("{**", StringComparison.Ordinal))
            .ToArray();

        Dictionary<string, string[]> methodsByRoute = endpoints
            .GroupBy(e => e.RoutePattern.RawText!.TrimStart('/'))
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Distinct().Order().ToArray());

        foreach (string route in ExpectedReads)
        {
            Assert.True(methodsByRoute.TryGetValue(route, out string[]? methods), $"Route {route} is not mapped.");
            Assert.Contains("GET", methods!);
        }

        string[] ungated = ["api/auth/logout", "api/setup"];
        foreach (RouteEndpoint endpoint in endpoints)
        {
            string route = endpoint.RoutePattern.RawText!.TrimStart('/');
            string[] methods = (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).ToArray();
            if (methods.All(m => m == "GET") || ungated.Contains(route))
            {
                continue;
            }

            Assert.True(endpoint.Metadata.GetMetadata<WebWriteMetadata>() is not null, $"{string.Join('/', methods)} {route} has no antiforgery gate.");
        }

        Assert.Equal(["POST"], methodsByRoute["api/auth/logout"]);
        Assert.Equal(["POST"], methodsByRoute["api/setup"]);
    }

    [Fact]
    public async Task The_tree_routes_are_gone()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        using HttpClient web = await WebTestClient.SignedInAsync(factory, user.Id);

        foreach (string url in new[] { "/api/trees", $"/api/trees/{Guid.NewGuid()}/search?q=a" })
        {
            HttpResponseMessage response = await web.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("not_found", (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task A_session_writes_through_a_service_as_the_web_client()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        using IServiceScope scope = factory.Services.CreateScope();
        Actor owner = await TestActors.CreateReadWriteAsync(scope.ServiceProvider, $"owner-{Guid.NewGuid():N}", ct);
        Actor web = ActorClaims.ToWebActor(ActorClaims.ToPrincipal(owner, "test"));
        Assert.Equal(owner.UserId, web.UserId);

        await scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
            web, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct);

        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        Assert.Equal(1, await db.Persons.CountAsync(ct));
        List<AuditEntry> rows = await db.AuditEntries.ToListAsync(ct);
        Assert.NotEmpty(rows);
        Assert.Single(rows.Select(r => r.BatchId).Distinct());
        Assert.All(rows, row =>
        {
            Assert.Equal("web", row.ClientName);
            Assert.Equal(Guid.Empty, row.ClientId);
            Assert.Equal(owner.UserId, row.ActorUserId);
        });
    }

    [Fact]
    public void Only_two_files_of_the_web_app_send_a_request_that_is_not_a_get()
    {
        string root = Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "src", "app");
        string[] sources = Directory.EnumerateFiles(root, "*.ts", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".spec.ts", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(sources);

        // Only a file that uses HttpClient can send a request, so a Set or Map's delete elsewhere is no write.
        string[] writers = sources
            .Where(f =>
            {
                string text = File.ReadAllText(f);
                return text.Contains("HttpClient", StringComparison.Ordinal) && WritingCall().IsMatch(text);
            })
            .Select(f => Path.GetFileName(f))
            .Order()
            .ToArray();

        Assert.Equal(["edit.service.ts", "session.service.ts"], writers);
    }

    [GeneratedRegex(@"\.(post|put|patch|delete)\s*[<(]")]
    private static partial Regex WritingCall();
}