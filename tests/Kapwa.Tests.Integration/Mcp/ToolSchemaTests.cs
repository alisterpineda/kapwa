using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Xunit;

namespace Kapwa.Tests.Integration.Mcp;

public class ToolSchemaTests(PostgresFixture postgres)
{
    private static readonly string[] JsonTypes = ["null", "boolean", "object", "array", "number", "string", "integer"];

    // The MCP specification asks for a plain name and a valid JSON Schema with an object at its root. The rest is Kapwa's own: a schema
    // says what every value is, points at nothing outside itself, and allows null only in an argument that may be left out.
    [Fact]
    public async Task Every_tool_publishes_valid_schemas_that_allow_null_only_in_an_optional_argument()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);

        IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: ct);

        Assert.NotEmpty(tools);
        Assert.All(tools, tool =>
        {
            Assert.Matches(@"^[A-Za-z0-9_.-]{1,128}\z", tool.Name);
            JsonElement input = tool.ProtocolTool.InputSchema;
            JsonElement output = Assert.NotNull(tool.ProtocolTool.OutputSchema);
            Assert.Equal("object", input.GetProperty("type").GetString());
            Assert.Equal("object", output.GetProperty("type").GetString());
            Assert.Empty(Problems(input, input, "input", nullable: false, nullableWhenOptional: true));
            Assert.Empty(Problems(output, output, "output", nullable: false, nullableWhenOptional: false));
        });
    }

    // The server makes its options anew for each request, so work hung on them would repeat on every call.
    [Fact]
    public async Task A_request_leaves_the_schemas_as_startup_made_them()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using KapwaApiFactory factory = new(await postgres.CreateEmptyDatabaseAsync());
        (string token, _) = await TestTokens.MintAsync(factory);
        Tool whoAmI = factory.Services.GetServices<McpServerTool>().Single(t => t.ProtocolTool.Name == "who_am_i").ProtocolTool;
        JsonElement input = whoAmI.InputSchema;
        JsonElement output = Assert.NotNull(whoAmI.OutputSchema);

        await using McpClient client = await McpTestClient.ConnectAsync(factory, token);
        await McpTestClient.CallOkAsync(client, "who_am_i", "{}", ct);

        // Two elements are equal only when they are the same place in the same document, so a rewrite shows even with the same text.
        Assert.True(input.Equals(whoAmI.InputSchema));
        Assert.True(output.Equals(Assert.NotNull(whoAmI.OutputSchema)));
    }

    // What is wrong with a schema and those inside it. A keyword it does not know is a problem too, so that one the SDK starts to write
    // is looked at before clients meet it.
    private static IEnumerable<string> Problems(JsonElement schema, JsonElement root, string path, bool nullable, bool nullableWhenOptional)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return [$"{path} is not an object"];
        }

        List<string> problems = [];
        if (!schema.TryGetProperty("type", out _) && !schema.TryGetProperty("$ref", out _))
        {
            problems.Add($"{path} does not say what it is");
        }

        string[] required = schema.TryGetProperty("required", out JsonElement names) ? [.. names.EnumerateArray().Select(n => n.GetString()!)] : [];
        foreach (JsonProperty keyword in schema.EnumerateObject())
        {
            JsonElement value = keyword.Value;
            switch (keyword.Name)
            {
                case "type" when value.ValueKind == JsonValueKind.String:
                    Check(JsonTypes.Contains(value.GetString()) && value.GetString() != "null");
                    break;
                case "type":
                    string?[] types = [.. value.EnumerateArray().Select(t => t.GetString())];
                    Check(nullable && types.Length == 2 && types[1] == "null" && types[0] != "null" && JsonTypes.Contains(types[0]));
                    break;
                case "$ref":
                    Check(Resolves(value.GetString()!));
                    break;
                case "properties":
                    problems.AddRange(value.EnumerateObject().SelectMany(p =>
                        Problems(p.Value, root, $"{path}.{p.Name}", nullableWhenOptional && !required.Contains(p.Name), nullableWhenOptional)));
                    break;
                case "items":
                    problems.AddRange(Problems(value, root, $"{path}[]", nullable: false, nullableWhenOptional));
                    break;
                case "additionalProperties":
                    problems.AddRange(Problems(value, root, $"{path}{{}}", nullable: false, nullableWhenOptional));
                    break;
                case "required":
                    Check(required.Length > 0 && required.Distinct().Count() == required.Length
                        && required.All(name => schema.GetProperty("properties").TryGetProperty(name, out _)));
                    break;
                case "default":
                    Check(value.ValueKind != JsonValueKind.Null || nullable);
                    break;
                case "description" or "format":
                    Check(value.ValueKind == JsonValueKind.String);
                    break;
                default:
                    Check(false);
                    break;
            }

            void Check(bool holds)
            {
                if (!holds)
                {
                    problems.Add($"{path} has {keyword.Name}: {value.GetRawText()}");
                }
            }
        }

        return problems;

        bool Resolves(string reference)
        {
            JsonElement target = root;
            return reference.StartsWith("#/", StringComparison.Ordinal)
                && reference[2..].Split('/').All(step => target.ValueKind == JsonValueKind.Object && target.TryGetProperty(step, out target));
        }
    }
}
