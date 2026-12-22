using System.Net;

using Kapwa.Api.Live;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class LiveHubTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Whoever_may_read_the_tree_may_connect_and_nobody_else()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (_, User viewer) = await TestTokens.MintAsync(factory, role: UserRole.Viewer);
        (_, User admin) = await TestTokens.MintAsync(factory, role: UserRole.Admin);
        (_, User none) = await TestTokens.MintAsync(factory, role: UserRole.None);
        using HttpClient viewerWeb = await WebTestClient.SignedInAsync(factory, viewer.Id);
        using HttpClient adminWeb = await WebTestClient.SignedInAsync(factory, admin.Id);
        using HttpClient noneWeb = await WebTestClient.SignedInAsync(factory, none.Id);
        using HttpClient anonymous = WebTestClient.Anonymous(factory);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(viewerWeb, ct));
        Assert.Equal(HttpStatusCode.Forbidden, await NegotiateAsync(noneWeb, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, await NegotiateAsync(anonymous, ct));

        HttpResponseMessage opened = await WebTestClient.SendJsonAsync(adminWeb, HttpMethod.Put, "/api/admin/access", new { publicAccess = true }, ct);
        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);

        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(noneWeb, ct));
        Assert.Equal(HttpStatusCode.OK, await NegotiateAsync(anonymous, ct));
    }

    // The request that begins every connection, which the hub's authorization answers.
    private static async Task<HttpStatusCode> NegotiateAsync(HttpClient web, CancellationToken ct) =>
        (await web.PostAsync($"{LiveHub.Path}/negotiate?negotiateVersion=1", null, ct)).StatusCode;
}
