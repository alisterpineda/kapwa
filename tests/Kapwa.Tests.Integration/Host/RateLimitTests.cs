using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Api.Security;
using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class RateLimitTests(PostgresFixture postgres)
{
    [Theory]
    [InlineData(RateLimits.UserPermitLimitSetting, "0")]
    [InlineData(RateLimits.UserPermitLimitSetting, "many")]
    [InlineData(RateLimits.VisitorPermitLimitSetting, "-5")]
    public async Task The_api_refuses_to_start_with_a_rate_limit_that_is_not_a_positive_whole_number(string setting, string value)
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString)
        {
            Settings = new Dictionary<string, string?> { [setting] = value },
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains(setting, error.Message);
    }

    [Fact]
    public async Task A_signed_in_user_is_refused_past_their_limit_and_another_user_is_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await LimitedFactoryAsync();
        (_, User a) = await TestTokens.MintAsync(factory);
        (_, User b) = await TestTokens.MintAsync(factory);

        using HttpClient webA = await WebTestClient.SignedInAsync(factory, a.Id);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await webA.GetAsync("/api/auth/me", ct)).StatusCode);
        }

        await AssertRateLimitedAsync(await webA.GetAsync("/api/auth/me", ct), ct);

        using HttpClient webB = await WebTestClient.SignedInAsync(factory, b.Id);
        Assert.Equal(HttpStatusCode.OK, (await webB.GetAsync("/api/auth/me", ct)).StatusCode);
    }

    [Fact]
    public async Task A_users_web_and_mcp_requests_share_one_limit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await LimitedFactoryAsync();
        (string tokenA, User a) = await TestTokens.MintAsync(factory);
        (string tokenB, _) = await TestTokens.MintAsync(factory);
        using HttpClient client = factory.CreateClient();

        for (int i = 0; i < 3; i++)
        {
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostMcpAsync(client, tokenA, ct)).StatusCode);
        }

        using HttpClient webA = await WebTestClient.SignedInAsync(factory, a.Id);
        await AssertRateLimitedAsync(await webA.GetAsync("/api/auth/me", ct), ct);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await PostMcpAsync(client, tokenB, ct)).StatusCode);
    }

    [Fact]
    public async Task Requests_refused_for_want_of_a_session_or_token_count_per_address()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await LimitedFactoryAsync();

        using HttpClient web = WebTestClient.FromPeer(factory, "203.0.113.3");
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await web.GetAsync($"/api/persons/{Guid.NewGuid()}", ct)).StatusCode);
        }

        await AssertRateLimitedAsync(await web.GetAsync($"/api/persons/{Guid.NewGuid()}", ct), ct);

        using HttpClient mcp = WebTestClient.FromPeer(factory, "203.0.113.4");
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await PostMcpAsync(mcp, "not-a-token", ct)).StatusCode);
        }

        await AssertRateLimitedAsync(await PostMcpAsync(mcp, "not-a-token", ct), ct);
    }

    [Fact]
    public async Task Visitors_are_limited_per_client_address()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await LimitedFactoryAsync();

        using HttpClient first = WebTestClient.FromPeer(factory, "203.0.113.1");
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/access", ct)).StatusCode);
        }

        await AssertRateLimitedAsync(await first.GetAsync("/api/access", ct), ct);

        using HttpClient second = WebTestClient.FromPeer(factory, "203.0.113.2");
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync("/api/access", ct)).StatusCode);
    }

    [Fact]
    public async Task Health_the_web_app_and_resource_metadata_are_never_limited()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await LimitedFactoryAsync();
        using HttpClient visitor = WebTestClient.FromPeer(factory, "203.0.113.5");

        foreach (string url in new[] { "/health", "/alive", "/", "/.well-known/oauth-protected-resource" })
        {
            for (int i = 0; i < 8; i++)
            {
                Assert.NotEqual(HttpStatusCode.TooManyRequests, (await visitor.GetAsync(url, ct)).StatusCode);
            }
        }

        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/api/access", ct)).StatusCode);
    }

    // A factory on its own database whose limits are low enough to reach, so every count starts at zero.
    private async Task<KapwaApiFactory> LimitedFactoryAsync() =>
        new(await postgres.CreateEmptyDatabaseAsync())
        {
            Settings = new Dictionary<string, string?> { [RateLimits.UserPermitLimitSetting] = "3", [RateLimits.VisitorPermitLimitSetting] = "3" },
        };

    private static Task<HttpResponseMessage> PostMcpAsync(HttpClient client, string token, CancellationToken ct) =>
        McpTestClient.PostAsync(client, McpTestClient.ToolsListRequest, token, ct);

    private static async Task AssertRateLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        TimeSpan retryAfter = Assert.NotNull(response.Headers.RetryAfter?.Delta);
        Assert.InRange(retryAfter.TotalSeconds, 1, 60);

        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("rate_limited", body.GetProperty("code").GetString());
        Assert.Equal("Too many requests. Wait a moment and try again.", body.GetProperty("message").GetString());
    }
}
