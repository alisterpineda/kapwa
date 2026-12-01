using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Kapwa.Core.Model;

using Xunit;

namespace Kapwa.Tests;

public class McpAuthTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Create_tree_call_without_a_valid_token_is_refused_with_401()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string connectionString = await postgres.CreateEmptyDatabaseAsync();
        TestDb testDb = new(connectionString);
        await using KapwaApiFactory factory = new(connectionString);
        using HttpClient client = factory.CreateClient();
        string refusedName = $"refused-{Guid.NewGuid()}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await CallCreateTreeAsync(refusedName, null)).StatusCode);

        string unknown = "kapwa_pat_" + new string('A', 43);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallCreateTreeAsync(refusedName, unknown)).StatusCode);

        (string expired, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite, lifetime: TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CallCreateTreeAsync(refusedName, expired)).StatusCode);

        Assert.Equal(0, await testDb.CountTreesNamedAsync(refusedName, ct));

        (string valid, _, _) = await TestTokens.MintAsync(factory, TokenScope.ReadWrite);
        Assert.NotEqual(HttpStatusCode.Unauthorized, (await CallCreateTreeAsync($"allowed-{Guid.NewGuid()}", valid)).StatusCode);

        async Task<HttpResponseMessage> CallCreateTreeAsync(string name, string? token)
        {
            string body = """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"create_tree","arguments":{"name":"NAME"}}}""".Replace("NAME", name);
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

            return await client.SendAsync(request, ct);
        }
    }
}