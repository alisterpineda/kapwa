using System.Security.Claims;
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
        "api/trees",
        "api/trees/{treeId:guid}/persons/{personId:guid}",
        "api/trees/{treeId:guid}/persons/{personId:guid}/pedigree",
        "api/trees/{treeId:guid}/citations/{citationId:guid}",
        "api/trees/{treeId:guid}/search",
        "api/trees/{treeId:guid}/media/{mediaId:guid}",
        "api/auth/me",
    ];

    [Fact]
    public async Task Every_rest_endpoint_reads_except_sign_out_and_setup()
    {
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        Dictionary<string, string[]> methodsByRoute = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => (Pattern: endpoint.RoutePattern.RawText!.TrimStart('/'), Endpoint: endpoint))
            .Where(e => e.Pattern.StartsWith("api/", StringComparison.Ordinal) && !e.Pattern.Contains("{**", StringComparison.Ordinal))
            .ToDictionary(
                e => e.Pattern,
                e => (e.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? []).Order().ToArray());

        foreach (string route in ExpectedReads)
        {
            Assert.True(methodsByRoute.ContainsKey(route), $"Route {route} is not mapped.");
        }

        Dictionary<string, string[]> writers = methodsByRoute.Where(r => r.Value is not ["GET"]).ToDictionary();
        Assert.Equal(["api/auth/logout", "api/setup"], writers.Keys.Order().ToArray());
        Assert.All(writers.Values, methods => Assert.Equal(["POST"], methods));

        ClaimsPrincipal signedIn = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Name, "someone")],
            "test"));
        Assert.Equal(TokenScope.ReadOnly, ActorClaims.ToWebActor(signedIn).Scope);
    }

    [Fact]
    public async Task A_session_cannot_write_through_a_service()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);
        using IServiceScope scope = factory.Services.CreateScope();
        (Actor owner, Guid treeId) = await TestTrees.NewTreeAsync(scope.ServiceProvider, Guid.NewGuid().ToString("N"), ct);
        Actor web = ActorClaims.ToWebActor(ActorClaims.ToPrincipal(owner, "test"));
        Assert.Equal(owner.UserId, web.UserId);

        BatchRejectedException refused = await Assert.ThrowsAsync<BatchRejectedException>(() =>
            scope.ServiceProvider.GetRequiredService<ConclusionService>().CreateAsync(
                web, treeId, new NewConclusion("person", new NewPerson("Ana", "female"), null, null), null, ct));

        Assert.Equal("forbidden_scope", refused.Code);
        KapwaDbContext db = scope.ServiceProvider.GetRequiredService<KapwaDbContext>();
        db.CurrentTreeId = treeId;
        Assert.Equal(0, await db.Persons.CountAsync(ct));
    }

    [Fact]
    public void Only_sign_out_sends_a_request_from_the_web_app_that_is_not_a_get()
    {
        string root = Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "src", "app");
        string[] sources = Directory.EnumerateFiles(root, "*.ts", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".spec.ts", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(sources);

        string[] writers = sources
            .SelectMany(f => WritingCall().Matches(File.ReadAllText(f)).Select(_ => Path.GetFileName(f)))
            .ToArray();

        Assert.Equal(["session.service.ts"], writers);
    }

    [GeneratedRegex(@"\.(post|put|patch|delete)\s*[<(]")]
    private static partial Regex WritingCall();
}