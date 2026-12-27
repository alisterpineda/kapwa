using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using Kapwa.Core.Model;
using Kapwa.Core.Services;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Host;

public class WebAuthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Me_answers_401_without_a_session_and_names_the_user_with_one()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        (_, User user) = await TestTokens.MintAsync(factory);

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
        (string token, User user) = await TestTokens.MintAsync(factory);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        using HttpRequestMessage withToken = new(HttpMethod.Get, "/api/auth/me");
        withToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.SendAsync(withToken, ct)).StatusCode);

        using HttpClient signedIn = await WebTestClient.SignedInAsync(factory, user.Id);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await McpTestClient.PostAsync(signedIn, McpTestClient.ToolsListRequest, token: null, ct)).StatusCode);
    }

    [Fact]
    public async Task Sign_out_needs_the_antiforgery_header_and_ends_the_session()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(postgres.ConnectionString);
        (_, User user) = await TestTokens.MintAsync(factory);

        using HttpClient anonymous = WebTestClient.Anonymous(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/auth/logout", null, ct)).StatusCode);

        using HttpClient signedIn = await WebTestClient.SignedInAsync(factory, user.Id);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/auth/me", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await signedIn.PostAsync("/api/auth/logout", null, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/auth/me", ct)).StatusCode);

        HttpResponseMessage signedOut = await WebTestClient.SendJsonAsync(signedIn, HttpMethod.Post, "/api/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await signedIn.GetAsync("/api/auth/me", ct)).StatusCode);
    }

    [Fact]
    public async Task The_first_sign_in_on_an_empty_database_creates_a_user_and_same_subject_reuses_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        using HttpClient anaClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-a", "Ana Cruz");
        Assert.Equal(0, await testDb.CountUsersAsync(ct));
        HttpResponseMessage callback = await anaClient.GetAsync("/api/auth/callback?returnUrl=/trees", ct);
        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        Assert.Equal("/trees", callback.Headers.Location!.OriginalString);
        JsonElement ana = await GetMeAsync(anaClient);
        Guid anaUserId = ana.GetProperty("userId").GetGuid();
        Assert.Equal("Ana Cruz", ana.GetProperty("userName").GetString());
        Assert.Equal(1, await testDb.CountUsersAsync(ct));

        using HttpClient againClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-a", "Ana Cruz");
        Assert.Equal(HttpStatusCode.Found, (await againClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        Assert.Equal(anaUserId, (await GetMeAsync(againClient)).GetProperty("userId").GetGuid());
        Assert.Equal(1, await testDb.CountUsersAsync(ct));

        using HttpClient clashClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-b", "ana cruz");
        Assert.Equal(HttpStatusCode.Found, (await clashClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        JsonElement clash = await GetMeAsync(clashClient);
        Guid clashUserId = clash.GetProperty("userId").GetGuid();
        Assert.NotEqual(anaUserId, clashUserId);
        Assert.StartsWith("oidc-", clash.GetProperty("userName").GetString());
        Assert.Equal(2, await testDb.CountUsersAsync(ct));

        using HttpClient bethClient = await WebTestClient.ExternallySignedInAsync(factory, "subject-c", "Beth");
        Assert.Equal(HttpStatusCode.Found, (await bethClient.GetAsync("/api/auth/callback", ct)).StatusCode);
        JsonElement beth = await GetMeAsync(bethClient);
        Assert.NotEqual(anaUserId, beth.GetProperty("userId").GetGuid());
        Assert.NotEqual(clashUserId, beth.GetProperty("userId").GetGuid());
        Assert.Equal("Beth", beth.GetProperty("userName").GetString());
        Assert.Equal(3, await testDb.CountUsersAsync(ct));

        string raceConnectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb raceDb = new(raceConnectionString);
        await using KapwaApiFactory raceFactory = new(raceConnectionString);
        HttpClient[] raceClients = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => WebTestClient.ExternallySignedInAsync(raceFactory, "subject-race", "race")));
        HttpResponseMessage[] raceCallbacks = await Task.WhenAll(raceClients.Select(c => c.GetAsync("/api/auth/callback", ct)));
        Assert.All(raceCallbacks, r => Assert.Equal(HttpStatusCode.Found, r.StatusCode));

        List<Guid> raceUserIds = [];
        foreach (HttpClient client in raceClients)
        {
            HttpResponseMessage me = await client.GetAsync("/api/auth/me", ct);
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            raceUserIds.Add((await me.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("userId").GetGuid());
            client.Dispose();
        }

        Assert.Single(raceUserIds.Distinct());
        Assert.Equal(1, await raceDb.CountUsersAsync(ct));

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
        await TestTokens.MintAsync(factory);
        await TestTokens.MintAsync(factory);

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
    public async Task Concurrent_sign_ins_for_distinct_subjects_create_distinct_users()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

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

        Assert.Equal(8, userIds.Distinct().Count());
        Assert.Equal(8, await testDb.CountUsersAsync(ct));
    }

    [Fact]
    public async Task On_an_instance_with_no_admin_the_next_sign_in_becomes_admin_and_later_ones_do_not()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        User existing;
        using (IServiceScope scope = factory.Services.CreateScope())
        {
            existing = await scope.ServiceProvider.GetRequiredService<UserService>().CreateAsync("existing", ct);
        }

        using HttpClient a = await WebTestClient.ExternallySignedInAsync(factory, "sub-a", "Ana");
        Assert.Equal(HttpStatusCode.Found, (await a.GetAsync("/api/auth/callback", ct)).StatusCode);
        Assert.Equal("admin", (await WebTestClient.GetOkAsync(a, "/api/auth/me", ct)).GetProperty("role").GetString());

        using HttpClient b = await WebTestClient.ExternallySignedInAsync(factory, "sub-b", "Ben");
        Assert.Equal(HttpStatusCode.Found, (await b.GetAsync("/api/auth/callback", ct)).StatusCode);
        Assert.Equal("none", (await WebTestClient.GetOkAsync(b, "/api/auth/me", ct)).GetProperty("role").GetString());

        Assert.Equal(
            ["None"],
            await testDb.QueryStringsAsync($"""SELECT "Role" FROM "Users" WHERE "Id" = '{existing.Id}'""", ct));
    }

    [Fact]
    public async Task A_web_sign_in_keeps_the_account_s_full_name_and_an_MCP_token_does_not_change_it()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        await SignInAsync(" Clara Whitfield ");
        Assert.Equal(["Clara Whitfield"], await FullNamesAsync());

        await using (McpClient mcp = await McpTestClient.ConnectAsync(factory, factory.JwtIssuer.IssueToken("sub-clara", clientId: "kapwa-mcp")))
        {
            await McpTestClient.CallOkAsync(mcp, "who_am_i", "{}", ct);
        }

        Assert.Equal(["Clara Whitfield"], await FullNamesAsync());

        await SignInAsync("Clara Moss");
        Assert.Equal(["Clara Moss"], await FullNamesAsync());

        await SignInAsync(fullName: null);
        Assert.Equal([""], await FullNamesAsync());

        async Task SignInAsync(string? fullName)
        {
            using HttpClient client = await WebTestClient.ExternallySignedInAsync(factory, "sub-clara", "clara", fullName: fullName);
            Assert.Equal(HttpStatusCode.Found, (await client.GetAsync("/api/auth/callback", ct)).StatusCode);
        }

        Task<List<string>> FullNamesAsync() => testDb.QueryStringsAsync("""SELECT COALESCE("FullName", '') FROM "Users" """, ct);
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