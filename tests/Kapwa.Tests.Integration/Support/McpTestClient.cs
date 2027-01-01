using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

using Xunit;

namespace Kapwa.Tests.Integration.Support;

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

    public const string ToolsListRequest = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    // Posts one JSON-RPC message to /mcp as an MCP client does, for a test that reads the HTTP answer itself.
    public static async Task<HttpResponseMessage> PostAsync(HttpClient client, string body, string? token, CancellationToken ct)
    {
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

    public static async Task<CallToolResult> CallJsonAsync(McpClient client, string tool, string argumentsJson, CancellationToken ct)
    {
        using JsonDocument document = JsonDocument.Parse(argumentsJson);
        Dictionary<string, object?> arguments = [];
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            arguments[property.Name] = property.Value.Clone();
        }

        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: ct);
        await ToolOutputSchemas.AssertMatchesAsync(client, tool, result, ct);
        return result;
    }

    public static async Task<JsonElement> CallOkAsync(McpClient client, string tool, string argumentsJson, CancellationToken ct)
    {
        CallToolResult result = await CallJsonAsync(client, tool, argumentsJson, ct);
        Assert.NotEqual(true, result.IsError);
        return result.StructuredContent!.Value;
    }

    public static async Task AssertRefusedAsync(McpClient client, string tool, string argumentsJson, string code, CancellationToken ct)
    {
        CallToolResult refused = await CallJsonAsync(client, tool, argumentsJson, ct);
        Assert.True(refused.IsError);
        Assert.StartsWith(code, Text(refused));
    }

    // One person through the get_people tool, who must be found.
    public static async Task<JsonElement> GetPersonAsync(McpClient client, Guid personId, CancellationToken ct) =>
        Assert.Single((await CallOkAsync(client, "get_people", $$$"""{"personIds": ["{{{personId}}}"]}""", ct)).GetProperty("people").EnumerateArray());

    // One person as GetPersonAsync gives them, with the citations of the answer by ID.
    public static async Task<(JsonElement Person, Dictionary<Guid, JsonElement> Citations)> GetPersonAndCitationsAsync(McpClient client, Guid personId, CancellationToken ct)
    {
        JsonElement read = await CallOkAsync(client, "get_people", $$$"""{"personIds": ["{{{personId}}}"]}""", ct);
        return (
            Assert.Single(read.GetProperty("people").EnumerateArray()),
            read.GetProperty("citations").EnumerateArray().ToDictionary(c => c.GetProperty("citationId").GetGuid()));
    }

    // One search through the search tool, given as its item's JSON; answers that search's result.
    public static async Task<JsonElement> SearchAsync(McpClient client, string searchJson, CancellationToken ct) =>
        Assert.Single((await CallOkAsync(client, "search", $$$"""{"searches": [{{{searchJson}}}]}""", ct)).GetProperty("searches").EnumerateArray());

    public static Task AssertSearchRefusedAsync(McpClient client, string searchJson, string code, CancellationToken ct) =>
        AssertRefusedAsync(client, "search", $$$"""{"searches": [{{{searchJson}}}]}""", code, ct);

    public static async Task<Guid> CreatePersonAsync(McpClient client, string name, CancellationToken ct) =>
        (await CallOkAsync(client, "create_person", $$$"""{"nameAsWritten": "{{{name}}}"}""", ct))
            .GetProperty("personId").GetGuid();

    // The person a search by FamilySearch ID finds, or null when none carries it.
    public static async Task<Guid?> FindPersonByExternalIdAsync(McpClient client, string familysearchId, CancellationToken ct)
    {
        JsonElement found = await SearchAsync(client, $$$"""{"kind": "person", "externalId": {"system": "familysearch", "value": "{{{familysearchId}}}"}}""", ct);
        JsonElement[] hits = [.. found.GetProperty("results").EnumerateArray()];
        Assert.True(hits.Length <= 1);
        return hits.Length == 0 ? null : hits[0].GetProperty("id").GetGuid();
    }

    // The ID of the one external ID the person carries.
    public static async Task<Guid> ExternalIdOfAsync(McpClient client, Guid personId, CancellationToken ct) =>
        Assert.Single((await GetPersonAsync(client, personId, ct)).GetProperty("externalIds").EnumerateArray()).GetProperty("id").GetGuid();

    public static async Task<Guid> CreatePlaceAsync(McpClient client, string name, Guid? parentPlaceId, CancellationToken ct)
    {
        string parentJson = parentPlaceId is null ? "" : $$$""", "parentPlaceId": "{{{parentPlaceId}}}" """;
        JsonElement created = await CallOkAsync(
            client, "create_place", $$$"""{"names": ["{{{name}}}"]{{{parentJson}}}}""", ct);
        return created.GetProperty("placeId").GetGuid();
    }

    public static async Task<Guid> AddFactAsync(McpClient client, string type, string role, Guid personId, string? date, CancellationToken ct, int? order = null)
    {
        string dateJson = date is null ? "" : $", \"date\": \"{date}\"";
        string orderJson = order is null ? "" : $", \"order\": {order}";
        JsonElement made = await CallOkAsync(
            client,
            "create_fact",
            $$$"""{"type": "{{{type}}}"{{{dateJson}}}{{{orderJson}}}, "participants": [{"personId": "{{{personId}}}", "role": "{{{role}}}"}]}""",
            ct);
        return made.GetProperty("factId").GetGuid();
    }

    public static async Task RelateAsync(McpClient client, Guid parent, Guid child, CancellationToken ct, string? type = null, string? status = null, int? order = null)
    {
        string typeJson = type is null ? "" : $", \"relationshipType\": \"{type}\"";
        string statusJson = status is null ? "" : $", \"status\": \"{status}\"";
        string orderJson = order is null ? "" : $", \"order\": {order}";
        await CallOkAsync(
            client,
            "create_relationship",
            $$$"""{"parentPersonId": "{{{parent}}}", "childPersonId": "{{{child}}}"{{{typeJson}}}{{{statusJson}}}{{{orderJson}}}}""",
            ct);
    }

    public static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
}