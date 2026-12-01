using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using Xunit;

namespace Kapwa.Tests;

public class WebAuthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Me_answers_401_without_a_session_and_names_the_user_with_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/me", ct)).StatusCode);

        using HttpClient signedIn = await WebTestClient.SignedInAsync(factory, user.Id);
        HttpResponseMessage response = await signedIn.GetAsync("/api/auth/me", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(user.Id, body.GetProperty("userId").GetGuid());
        Assert.Equal(user.UserName, body.GetProperty("userName").GetString());
        Assert.Contains(
            response.Headers.GetValues("Set-Cookie"),
            c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal) && !c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_bearer_token_does_not_open_the_rest_api_and_a_session_does_not_open_mcp()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        (string token, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        using HttpRequestMessage withToken = new(HttpMethod.Get, "/api/auth/me");
        withToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(withToken, ct)).StatusCode);

        using HttpClient signedIn = await WebTestClient.SignedInAsync(factory, user.Id);
        using HttpRequestMessage mcp = new(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        mcp.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        mcp.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.SendAsync(mcp, ct)).StatusCode);
    }

    [Fact]
    public async Task Sign_out_needs_the_antiforgery_header_and_ends_the_session()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        (_, User user, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/auth/logout", null, ct)).StatusCode);

        using HttpClient signedIn = await WebTestClient.SignedInAsync(factory, user.Id);
        HttpResponseMessage me = await signedIn.GetAsync("/api/auth/me", ct);
        string xsrf = me.Headers.GetValues("Set-Cookie")
            .Select(c => c.Split(';')[0])
            .Single(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal))["XSRF-TOKEN=".Length..];

        Assert.Equal(HttpStatusCode.BadRequest, (await signedIn.PostAsync("/api/auth/logout", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/auth/me", ct)).StatusCode);

        using HttpRequestMessage logout = new(HttpMethod.Post, "/api/auth/logout");
        logout.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        Assert.Equal(HttpStatusCode.NoContent, (await signedIn.SendAsync(logout, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync("/api/auth/me", ct)).StatusCode);
    }

    [Fact]
    public async Task The_first_sign_in_adopts_the_only_user_and_another_subject_gets_a_new_user()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        using HttpClient setupClient = WebTestClient.Anonymous(factory);
        HttpResponseMessage setup = await setupClient.PostAsJsonAsync("/api/setup", new { userName = "Ana Cruz", clientName = "c" }, ct);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
        Guid setupUserId = (await setup.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("userId").GetGuid();

        using HttpClient anaClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-a", "ana");
        HttpResponseMessage callback = await anaClient.GetAsync("/api/auth/callback?returnUrl=/trees", ct);
        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        Assert.Equal("/trees", callback.Headers.Location!.OriginalString);
        JsonElement ana = await GetMeAsync(anaClient);
        Assert.Equal(setupUserId, ana.GetProperty("userId").GetGuid());
        Assert.Equal("Ana Cruz", ana.GetProperty("userName").GetString());

        using HttpClient bethClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-b", "beth");
        Assert.Equal(HttpStatusCode.Found, (await bethClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        JsonElement beth = await GetMeAsync(bethClient);
        Assert.NotEqual(setupUserId, beth.GetProperty("userId").GetGuid());
        Assert.Equal("beth", beth.GetProperty("userName").GetString());
        Assert.Equal(2, await testDb.CountUsersAsync(ct));

        using HttpClient clashClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-c", "BETH");
        Assert.Equal(HttpStatusCode.Found, (await clashClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        JsonElement clash = await GetMeAsync(clashClient);
        Assert.NotEqual(beth.GetProperty("userId").GetGuid(), clash.GetProperty("userId").GetGuid());
        Assert.StartsWith("oidc-", clash.GetProperty("userName").GetString());

        using HttpClient againClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-a", "ana");
        Assert.Equal(HttpStatusCode.Found, (await againClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        Assert.Equal(setupUserId, (await GetMeAsync(againClient)).GetProperty("userId").GetGuid());
        Assert.Equal(3, await testDb.CountUsersAsync(ct));

        async Task<JsonElement> GetMeAsync(HttpClient client)
        {
            HttpResponseMessage me = await client.GetAsync("/api/auth/me", ct);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            return await me.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
    }

    [Fact]
    public async Task The_callback_refuses_a_caller_with_no_external_sign_in_and_an_outside_return_url()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        await using KapwaApiFactory factory = new(connectionString);

        // Two users already exist, so no sign-in adopts anyone.
        await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        await TestTokens.MintAsync(factory, TokenScope.ReadWrite);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/auth/callback", ct)).StatusCode);

        Assert.Equal("/", await CallbackLocationAsync(factory, "//evil.example/x"));
        Assert.Equal("/", await CallbackLocationAsync(factory, "/\\evil.example/x"));
        Assert.Equal("/", await CallbackLocationAsync(factory, "/\t/evil.example/x"));
        Assert.Equal("/", await CallbackLocationAsync(factory, "/x\r\ny"));
        Assert.Equal("/deep/link?a=1#b", await CallbackLocationAsync(factory, "/deep/link?a=1#b"));
        Assert.Equal("http://localhost:4200/x", await CallbackLocationAsync(factory, "http://localhost:4200/x"));
        Assert.Equal("/", await CallbackLocationAsync(factory, "http://evil.example/x"));
        Assert.Equal("/", await CallbackLocationAsync(factory, "http://localhost.evil.example/x"));

        await using WebApplicationFactory<Program> production = factory.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        Assert.Equal("/", await CallbackLocationAsync(production, "http://localhost:4200/x"));
        Assert.Equal("/x", await CallbackLocationAsync(production, "/x"));

        async Task<string> CallbackLocationAsync(WebApplicationFactory<Program> host, string returnUrl)
        {
            using HttpClient client = await WebTestClient.ExternallySignedInAsync(host, $"subject-{Guid.NewGuid()}", $"name-{Guid.NewGuid()}");
            HttpResponseMessage response = await client.GetAsync($"/api/auth/callback?returnUrl={Uri.EscapeDataString(returnUrl)}", ct);
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            return response.Headers.Location!.OriginalString;
        }
    }

    [Fact]
    public async Task A_sign_in_before_setup_creates_no_user_and_leaves_setup_open()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        using HttpClient early = await WebTestClient.ExternallySignedInAsync(factory, "subject-early", "early");
        Assert.Equal(HttpStatusCode.Conflict, (await early.GetAsync("/api/auth/callback", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await early.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(0, await testDb.CountUsersAsync(ct));

        using HttpClient setupClient = WebTestClient.Anonymous(factory);
        HttpResponseMessage setup = await setupClient.PostAsJsonAsync("/api/setup", new { userName = "owner", clientName = "c" }, ct);
        Assert.Equal(HttpStatusCode.OK, setup.StatusCode);
    }

    [Fact]
    public async Task Sign_ins_arriving_together_give_the_only_user_to_one_subject()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        using HttpClient setupClient = WebTestClient.Anonymous(factory);
        HttpResponseMessage setup = await setupClient.PostAsJsonAsync("/api/setup", new { userName = "owner", clientName = "c" }, ct);
        Guid setupUserId = (await setup.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("userId").GetGuid();

        HttpClient[] clients = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => WebTestClient.ExternallySignedInAsync(factory, $"subject-{i}", $"name-{i}")));
        HttpResponseMessage[] callbacks = await Task.WhenAll(clients.Select(c => c.GetAsync("/api/auth/callback", ct)));
        Assert.All(callbacks, r => Assert.Equal(HttpStatusCode.Found, r.StatusCode));

        List<Guid> userIds = [];
        foreach (HttpClient client in clients)
        {
            JsonElement me = await (await client.GetAsync("/api/auth/me", ct)).Content.ReadFromJsonAsync<JsonElement>(ct);
            userIds.Add(me.GetProperty("userId").GetGuid());
            client.Dispose();
        }

        Assert.Single(userIds, id => id == setupUserId);
        Assert.Equal(8, userIds.Distinct().Count());
        Assert.Equal(8, await testDb.CountUsersAsync(ct));
    }

    [Fact]
    public async Task Login_answers_404_when_no_provider_is_configured()
    {
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        using HttpClient client = WebTestClient.Anonymous(factory);

        HttpResponseMessage response = await client.GetAsync("/api/auth/login", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}