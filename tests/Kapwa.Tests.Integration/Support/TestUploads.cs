using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

using ModelContextProtocol.Client;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

// Asks for upload addresses over MCP and sends files to them.
public static class TestUploads
{
    public static async Task<string> UrlAsync(McpClient client, string tool, string arguments, CancellationToken ct) =>
        (await McpTestClient.CallOkAsync(client, tool, arguments, ct)).GetProperty("uploadUrl").GetString()!;

    // Sends the bytes as a script or curl does: the file is the request body, with no session cookie, no token and no antiforgery header.
    public static Task<HttpResponseMessage> SendAsync(HttpClient anyone, string uploadUrl, byte[] bytes, CancellationToken ct) =>
        anyone.PostAsync(uploadUrl, new ByteArrayContent(bytes), ct);

    public static async Task AssertRefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code, CancellationToken ct)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("code").GetString());
    }
}
