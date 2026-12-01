using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests;

public static class McpTestClient
{
    public static async Task<McpClient> ConnectAsync(KapwaApiFactory factory, string? token)
    {
        Dictionary<string, string>? headers = token is null
            ? null
            : new Dictionary<string, string> { ["Authorization"] = $"Bearer {token}" };
        HttpClientTransport transport = new(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = headers,
            },
            factory.CreateClient(),
            null,
            true);
        return await McpClient.CreateAsync(transport, cancellationToken: TestContext.Current.CancellationToken);
    }
}