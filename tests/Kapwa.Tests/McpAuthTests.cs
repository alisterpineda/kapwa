using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.IdentityModel.Tokens;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Npgsql;

using Xunit;

namespace Kapwa.Tests;

public class McpAuthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task On_an_instance_with_no_admin_the_first_token_makes_its_user_admin()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);

        Assert.Equal("Admin", await RoleOfNewUserAsync("mcp-a"));
        Assert.Equal("None", await RoleOfNewUserAsync("mcp-b"));

        async Task<string> RoleOfNewUserAsync(string subject)
        {
            await using McpClient mcp = await McpTestClient.ConnectAsync(factory, factory.JwtIssuer.IssueToken(subject, clientId: "kapwa-mcp"));
            JsonElement me = await McpTestClient.CallOkAsync(mcp, "who_am_i", "{}", ct);
            return Assert.Single(await testDb.QueryStringsAsync(
                $"""SELECT "Role" FROM "Users" WHERE "Id" = '{me.GetProperty("userId").GetGuid()}'""", ct));
        }
    }

    [Fact]
    public async Task Mcp_validates_oauth_tokens_publishes_resource_metadata_auto_provisions_users_and_is_404_when_unconfigured()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient client = factory.CreateClient();

        using RSA otherRsa = RSA.Create(2048);
        RsaSecurityKey wrongKey = new(otherRsa) { KeyId = "wrong-key" };

        string?[] invalidTokens =
        [
            null,
            "not-a-jwt",
            "kapwa_pat_" + new string('A', 43),
            factory.JwtIssuer.IssueToken("sub-expired", lifetime: TimeSpan.FromMinutes(-1)),
            factory.JwtIssuer.IssueToken("sub-wrong-key", signingKey: wrongKey),
            factory.JwtIssuer.IssueToken("sub-wrong-issuer", issuer: "https://other.example/realms/kapwa"),
            factory.JwtIssuer.IssueToken("sub-wrong-audience", audience: "other-app"),
            factory.JwtIssuer.IssueToken("sub-no-client", clientId: null),
            factory.JwtIssuer.IssueToken("sub-blank-client", clientId: "   "),
            factory.JwtIssuer.IssueToken("sub-long-client", clientId: new string('a', 257)),
            factory.JwtIssuer.IssueToken("sub-ctrl-client", clientId: "bad\nclient"),
            factory.JwtIssuer.IssueToken("sub-web-client", clientId: "web"),
            factory.JwtIssuer.IssueToken("sub-web-upper", clientId: "Web"),
            factory.JwtIssuer.IssueToken("sub-migration-client", clientId: "migration"),
            factory.JwtIssuer.IssueToken("sub-migration-upper", clientId: "Migration"),
            factory.JwtIssuer.IssueToken(subject: null),
        ];

        foreach (string? token in invalidTokens)
        {
            HttpResponseMessage refused = await CallCreateConclusionAsync(client, token);
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            AuthenticationHeaderValue challenge = Assert.Single(refused.Headers.WwwAuthenticate);
            Assert.Equal("Bearer", challenge.Scheme);
            Assert.Contains("resource_metadata=\"", challenge.Parameter, StringComparison.Ordinal);
        }

        Assert.All(await testDb.CountRecordRowsAsync(ct, withAudit: true), count => Assert.Equal(0, count));
        Assert.Equal(0, await testDb.CountUsersAsync(ct));

        foreach (string metadataPath in new[] { "/.well-known/oauth-protected-resource", "/.well-known/oauth-protected-resource/mcp" })
        {
            HttpResponseMessage metadataResponse = await client.GetAsync(metadataPath, ct);
            Assert.Equal(HttpStatusCode.OK, metadataResponse.StatusCode);
            JsonElement metadata = await metadataResponse.Content.ReadFromJsonAsync<JsonElement>(ct);
            string[] servers = metadata.GetProperty("authorization_servers").EnumerateArray().Select(s => s.GetString()!).ToArray();
            Assert.Contains(factory.JwtIssuer.Issuer, servers);
            string[] methods = metadata.GetProperty("bearer_methods_supported").EnumerateArray().Select(m => m.GetString()!).ToArray();
            Assert.Equal(["header"], methods);
        }

        string sharedSubject = "shared-oidc-subject";
        string firstToken = factory.JwtIssuer.IssueToken(sharedSubject, clientId: "kapwa-mcp", preferredUserName: "Ana Cruz");
        Guid firstMcpUserId;
        await using (McpClient mcp = await McpTestClient.ConnectAsync(factory, firstToken))
        {
            JsonElement me = await McpTestClient.CallOkAsync(mcp, "who_am_i", "{}", ct);
            firstMcpUserId = me.GetProperty("userId").GetGuid();
            Assert.Equal("Ana Cruz", me.GetProperty("userName").GetString());
            Assert.Equal("kapwa-mcp", me.GetProperty("clientId").GetString());

            JsonElement created = await McpTestClient.CallOkAsync(
                mcp,
                "create_conclusion",
                """{"kind": "person", "person": {"nameAsWritten": "Ana"}}""",
                ct);
            Guid batchId = created.GetProperty("batchId").GetGuid();
            List<string> auditClientIds = await testDb.QueryStringsAsync($"""SELECT "ClientId" FROM "AuditEntries" WHERE "BatchId" = '{batchId}'""", ct);
            Assert.NotEmpty(auditClientIds);
            Assert.All(auditClientIds, clientId => Assert.Equal("kapwa-mcp", clientId));
        }

        Assert.Equal(1, await testDb.CountUsersAsync(ct));

        // A second token using the RFC 9068 client_id claim instead of azp auto-provisions a second user.
        string secondToken = factory.JwtIssuer.IssueToken("second-oidc-subject", clientId: "cli-agent", preferredUserName: "Luis", useClientIdClaim: true);
        await using (McpClient mcp2 = await McpTestClient.ConnectAsync(factory, secondToken))
        {
            JsonElement me = await McpTestClient.CallOkAsync(mcp2, "who_am_i", "{}", ct);
            Assert.NotEqual(firstMcpUserId, me.GetProperty("userId").GetGuid());
            Assert.Equal("Luis", me.GetProperty("userName").GetString());
            Assert.Equal("cli-agent", me.GetProperty("clientId").GetString());
        }

        Assert.Equal(2, await testDb.CountUsersAsync(ct));

        // Web SSO for the same subject resolves to the same User created by MCP.
        using HttpClient web = await WebTestClient.ExternallySignedInAsync(factory, sharedSubject, "Ana Cruz");
        HttpResponseMessage callback = await web.GetAsync("/api/auth/callback", ct);
        Assert.Equal(HttpStatusCode.Found, callback.StatusCode);
        JsonElement webMe = await WebTestClient.GetOkAsync(web, "/api/auth/me", ct);
        Assert.Equal(firstMcpUserId, webMe.GetProperty("userId").GetGuid());
        Assert.Equal(2, await testDb.CountUsersAsync(ct));

        // When McpAuth is omitted, /mcp and /.well-known/oauth-protected-resource return 404 (not SPA HTML).
        string unconfiguredCs = await postgres.CreateEmptyDatabaseAsync();
        await using (KapwaApiFactory unconfigured = new(unconfiguredCs, enableMcpAuth: false))
        {
            using HttpClient unconfiguredClient = unconfigured.CreateClient();
            Assert.Equal(HttpStatusCode.NotFound, (await CallCreateConclusionAsync(unconfiguredClient, null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await unconfiguredClient.GetAsync("/mcp", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await unconfiguredClient.GetAsync("/.well-known/oauth-protected-resource", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await unconfiguredClient.GetAsync("/.well-known/oauth-protected-resource/mcp", ct)).StatusCode);
        }

        // Partial or reserved McpAuth configuration fails startup with InvalidOperationException.
        foreach ((string key, string value)[] badConfig in new (string, string)[][]
        {
            [("McpAuth:Authority", factory.JwtIssuer.Issuer)],
            [("McpAuth:Audience", "kapwa-mcp")],
            [("McpAuth:Authority", factory.JwtIssuer.Issuer), ("McpAuth:Audience", "web")],
            [("McpAuth:Authority", factory.JwtIssuer.Issuer), ("McpAuth:Audience", "Migration")],
        })
        {
            await using WebApplicationFactory<Program> badFactory = new KapwaApiFactory(unconfiguredCs, enableMcpAuth: false)
                .WithWebHostBuilder(b =>
                {
                    foreach ((string key, string value) in badConfig)
                    {
                        b.UseSetting(key, value);
                    }
                });
            Assert.Throws<InvalidOperationException>(() => badFactory.CreateClient());
        }

        async Task<HttpResponseMessage> CallCreateConclusionAsync(HttpClient target, string? token)
        {
            string body = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"create_conclusion","arguments":{"kind":"person","person":{"nameAsWritten":"NAME"}}}}""";
            using HttpRequestMessage request = new(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            return await target.SendAsync(request, ct);
        }
    }
}
