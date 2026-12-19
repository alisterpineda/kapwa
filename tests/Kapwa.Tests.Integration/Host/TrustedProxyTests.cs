using System.Net;

using Kapwa.Api.Security;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class TrustedProxyTests(PostgresFixture postgres)
{
    private const string Peer = "172.18.0.3";
    private const string BaseAddress = "http://kapwa.test";
    private const string Hsts = "Strict-Transport-Security";

    [Theory]
    [InlineData("proxy.example")]
    [InlineData("172.18")]
    [InlineData("10.0.0.0/33")]
    [InlineData("172.18.0.0/")]
    public async Task The_api_refuses_to_start_with_a_trusted_proxy_that_is_not_an_address_or_range(string entry)
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString)
        {
            Settings = new Dictionary<string, string?> { [TrustedProxies.Setting] = entry },
        };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains(TrustedProxies.Setting, error.Message);
        Assert.Contains(entry, error.Message);
    }

    [Theory]
    [InlineData("172.18.0.3")]
    [InlineData("172.18.0.0/16")]
    [InlineData("172.18.0.9/16")]
    [InlineData("10.0.0.1, 172.18.0.0/16")]
    public async Task A_trusted_proxys_forwarded_https_is_taken(string setting)
    {
        await using KapwaApiFactory factory = await FactoryAsync(setting);
        await using WebApplicationFactory<Program> production = InProduction(factory);

        HttpResponseMessage response = await GetAccessAsync(production, Peer, ("X-Forwarded-Proto", "https"));

        Assert.True(response.Headers.Contains(Hsts));
    }

    [Fact]
    public async Task A_proxy_seen_as_an_ipv4_mapped_address_is_trusted_by_its_ipv4_range()
    {
        await using KapwaApiFactory factory = await FactoryAsync("172.18.0.0/16");
        await using WebApplicationFactory<Program> production = InProduction(factory);

        HttpResponseMessage response = await GetAccessAsync(production, "::ffff:172.18.0.3", ("X-Forwarded-Proto", "https"));

        Assert.True(response.Headers.Contains(Hsts));
    }

    [Fact]
    public async Task A_proxy_listed_as_an_ipv4_mapped_address_is_trusted_by_its_ipv4_address()
    {
        await using KapwaApiFactory factory = await FactoryAsync("::ffff:172.18.0.3");
        await using WebApplicationFactory<Program> production = InProduction(factory);

        HttpResponseMessage response = await GetAccessAsync(production, Peer, ("X-Forwarded-Proto", "https"));

        Assert.True(response.Headers.Contains(Hsts));
    }

    [Fact]
    public async Task An_untrusted_proxys_forwarded_https_is_ignored()
    {
        await using KapwaApiFactory factory = await FactoryAsync("10.0.0.0/8");
        await using WebApplicationFactory<Program> production = InProduction(factory);

        HttpResponseMessage response = await GetAccessAsync(production, Peer, ("X-Forwarded-Proto", "https"));

        Assert.False(response.Headers.Contains(Hsts));
    }

    [Fact]
    public async Task With_no_setting_only_loopback_is_trusted()
    {
        await using KapwaApiFactory factory = await FactoryAsync(null);
        await using WebApplicationFactory<Program> production = InProduction(factory);

        Assert.True((await GetAccessAsync(production, "127.0.0.1", ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));
        Assert.False((await GetAccessAsync(production, Peer, ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));
    }

    [Fact]
    public async Task A_trusted_proxys_forwarded_host_is_ignored()
    {
        await using KapwaApiFactory factory = await FactoryAsync("172.18.0.0/16");
        await using WebApplicationFactory<Program> production = InProduction(factory);

        HttpResponseMessage response = await GetAccessAsync(
            production, Peer, ("X-Forwarded-Proto", "https"), ("X-Forwarded-Host", "localhost"));

        Assert.True(response.Headers.Contains(Hsts));
    }

    [Fact]
    public async Task A_setting_replaces_the_default_trust_of_loopback()
    {
        await using KapwaApiFactory other = await FactoryAsync("10.0.0.0/8");
        await using WebApplicationFactory<Program> otherProduction = InProduction(other);
        Assert.False((await GetAccessAsync(otherProduction, "127.0.0.1", ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));

        await using KapwaApiFactory loopback = await FactoryAsync("127.0.0.1");
        await using WebApplicationFactory<Program> loopbackProduction = InProduction(loopback);
        Assert.True((await GetAccessAsync(loopbackProduction, "127.0.0.1", ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));
    }

    [Fact]
    public async Task Behind_a_trusted_proxy_each_client_has_its_own_visitor_limit()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await FactoryAsync("172.18.0.0/16", visitorLimit: 1);
        using HttpClient client = WebTestClient.FromPeer(factory, Peer, BaseAddress);

        Assert.Equal(HttpStatusCode.OK, (await GetWithAsync(client, "203.0.113.1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetWithAsync(client, "203.0.113.1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetWithAsync(client, "203.0.113.2", ct)).StatusCode);
    }

    [Fact]
    public async Task An_untrusted_proxys_forwarded_client_is_ignored()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = await FactoryAsync("10.0.0.0/8", visitorLimit: 1);
        using HttpClient client = WebTestClient.FromPeer(factory, Peer, BaseAddress);

        Assert.Equal(HttpStatusCode.OK, (await GetWithAsync(client, "203.0.113.1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetWithAsync(client, "203.0.113.2", ct)).StatusCode);
    }

    [Fact]
    public async Task An_untrusted_proxy_is_named_in_one_warning()
    {
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = await FactoryAsync("10.0.0.0/8", logs: logs);

        for (int i = 0; i < 3; i++)
        {
            await GetAccessAsync(factory, Peer, ("X-Forwarded-Proto", "https"));
        }

        string warning = Assert.Single(ProxyWarnings(logs));
        Assert.Contains(Peer, warning);
    }

    [Fact]
    public async Task An_untrusted_proxy_that_arrives_ipv4_mapped_is_named_by_its_ipv4_address()
    {
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = await FactoryAsync("10.0.0.0/8", logs: logs);

        await GetAccessAsync(factory, "::ffff:172.18.0.3", ("X-Forwarded-Proto", "https"));

        string warning = Assert.Single(ProxyWarnings(logs));
        Assert.Contains(Peer, warning);
        Assert.DoesNotContain("::ffff:", warning);
    }

    [Fact]
    public async Task A_trusted_proxy_is_not_warned_about()
    {
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = await FactoryAsync("172.18.0.0/16", logs: logs);

        for (int i = 0; i < 3; i++)
        {
            await GetAccessAsync(factory, Peer, ("X-Forwarded-Proto", "https"));
        }

        Assert.Empty(ProxyWarnings(logs));
    }

    [Fact]
    public async Task The_forwarded_headers_variable_trusts_any_proxy_and_warns_at_startup()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory factory = await FactoryAsync(null, visitorLimit: 1, logs: logs, forwardedHeadersVariable: true);
        using HttpClient client = WebTestClient.FromPeer(factory, Peer, BaseAddress);

        Assert.Equal(HttpStatusCode.OK, (await GetWithAsync(client, "198.51.100.7, 203.0.113.1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetWithAsync(client, "198.51.100.8, 203.0.113.1", ct)).StatusCode);

        Assert.Single(
            logs.Entries,
            e => e.Level == LogLevel.Warning
                && e.Message.Contains("ASPNETCORE_FORWARDEDHEADERS_ENABLED", StringComparison.Ordinal)
                && e.Message.Contains(TrustedProxies.Setting, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_trusted_proxies_setting_wins_over_the_forwarded_headers_variable()
    {
        CapturingLoggerProvider logs = new();
        await using KapwaApiFactory other = await FactoryAsync("10.0.0.0/8", logs: logs, forwardedHeadersVariable: true);
        await using WebApplicationFactory<Program> otherProduction = InProduction(other);
        Assert.False((await GetAccessAsync(otherProduction, Peer, ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("ASPNETCORE_FORWARDEDHEADERS_ENABLED", StringComparison.Ordinal));

        await using KapwaApiFactory listed = await FactoryAsync("172.18.0.0/16", forwardedHeadersVariable: true);
        await using WebApplicationFactory<Program> listedProduction = InProduction(listed);
        Assert.True((await GetAccessAsync(listedProduction, Peer, ("X-Forwarded-Proto", "https"))).Headers.Contains(Hsts));
    }

    private static List<string> ProxyWarnings(CapturingLoggerProvider logs) =>
        logs.Entries
            .Where(e => e.Level == LogLevel.Warning && e.Message.Contains(TrustedProxies.Setting, StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToList();

    // A factory on its own database, so the rate limit counts start at zero.
    private async Task<KapwaApiFactory> FactoryAsync(
        string? trustedProxies, int? visitorLimit = null, CapturingLoggerProvider? logs = null,
        bool forwardedHeadersVariable = false)
    {
        Dictionary<string, string?> settings = [];
        if (trustedProxies is not null)
        {
            settings[TrustedProxies.Setting] = trustedProxies;
        }

        if (visitorLimit is { } limit)
        {
            settings[RateLimits.VisitorPermitLimitSetting] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (forwardedHeadersVariable)
        {
            settings["ForwardedHeaders_Enabled"] = "true";
        }

        return new KapwaApiFactory(await postgres.CreateEmptyDatabaseAsync()) { Settings = settings, LoggerProvider = logs };
    }

    private static WebApplicationFactory<Program> InProduction(KapwaApiFactory factory) =>
        factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));

    private static async Task<HttpResponseMessage> GetAccessAsync(
        WebApplicationFactory<Program> host, string peer, params (string Name, string Value)[] headers)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using HttpClient client = WebTestClient.FromPeer(host, peer, BaseAddress);
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/access");
        foreach ((string name, string value) in headers)
        {
            request.Headers.Add(name, value);
        }

        HttpResponseMessage response = await client.SendAsync(request, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    private static Task<HttpResponseMessage> GetWithAsync(HttpClient client, string forwardedFor, CancellationToken ct)
    {
        HttpRequestMessage request = new(HttpMethod.Get, "/api/access");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return client.SendAsync(request, ct);
    }
}
