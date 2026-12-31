using System.Globalization;
using System.Text.Json;

using ModelContextProtocol.Protocol;

namespace Kapwa.Api.Mcp;

// Checks a tool call's arguments against the schema the tool publishes, before they are bound to its parameters. The SDK answers a call
// it cannot bind with an error that names nothing, and drops a field it does not know without a word, so a client could neither correct
// the call nor learn that text it sent was lost.
public static class ToolArguments
{
    // The most problems one refusal lists.
    private const int MaxProblems = 5;

    // What is wrong with the arguments, or null when they can be bound. A null where text, a list or an object belongs is left to the
    // tool, whose own checks name it. A read-only tool ignores an argument it does not take, so a client that still holds an older
    // schema can send one along; a tool that writes refuses it, since what it holds would be lost.
    public static string? Problem(Tool tool, IDictionary<string, JsonElement>? arguments)
    {
        JsonElement schema = tool.InputSchema;
        IDictionary<string, JsonElement> given = arguments ?? new Dictionary<string, JsonElement>();
        List<string> problems = [];
        foreach (string name in Required(schema).Where(name => !given.ContainsKey(name)))
        {
            string received = given.Count == 0 ? "no arguments" : string.Join(", ", given.Keys);
            problems.Add($"{name} is required: {Describe(Field(schema, name, StringComparison.Ordinal))}. Received: {received}.");
        }

        foreach ((string name, JsonElement value) in given)
        {
            if (Field(schema, name, StringComparison.Ordinal) is { } field)
            {
                Check(field, value, name, problems);
            }
            else if (tool.Annotations?.ReadOnlyHint != true)
            {
                problems.Add($"{tool.Name} takes no {name}. It takes: {FieldNames(schema)}.");
            }
        }

        return problems.Count == 0 ? null : string.Join(' ', problems.Take(MaxProblems));
    }

    private static void Check(JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        string type = TypeOf(schema);
        if (value.ValueKind == JsonValueKind.Null && (AllowsNull(schema) || !(type is "integer" or "number" or "boolean" || IsId(schema))))
        {
            return;
        }

        if (!Fits(schema, type, value))
        {
            problems.Add($"{path} must be {Describe(schema)}; received {Received(value)}.");
            return;
        }

        if (type == "array" && schema.TryGetProperty("items", out JsonElement items))
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                Check(items, item, $"{path}[{index++}]", problems);
            }
        }
        else if (type == "object")
        {
            CheckFields(schema, value, path, problems);
        }
    }

    // Field names are matched as the SDK binds them, ignoring case.
    private static void CheckFields(JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        foreach (string name in Required(schema))
        {
            if (!value.EnumerateObject().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                problems.Add($"{path}.{name} is required: {Describe(Field(schema, name, StringComparison.Ordinal))}.");
            }
        }

        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (Field(schema, property.Name, StringComparison.OrdinalIgnoreCase) is { } field)
            {
                Check(field, property.Value, $"{path}.{property.Name}", problems);
            }
            else
            {
                problems.Add($"{path} takes no {property.Name}. It takes: {FieldNames(schema)}.");
            }
        }
    }

    // A whole number may come as text, as the SDK reads it.
    private static bool Fits(JsonElement schema, string type, JsonElement value) => type switch
    {
        "array" => value.ValueKind == JsonValueKind.Array,
        "object" => value.ValueKind == JsonValueKind.Object,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _))
            || (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)),
        "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
        "string" => value.ValueKind == JsonValueKind.String && (!IsId(schema) || value.TryGetGuid(out _)),
        _ => true,
    };

    private static string Describe(JsonElement? schema)
    {
        if (schema is not { } given)
        {
            return "a value";
        }

        return TypeOf(given) switch
        {
            "array" when given.TryGetProperty("items", out JsonElement items) => TypeOf(items) switch
            {
                "object" => $"an array of objects {{{FieldNames(items)}}}",
                "string" when IsId(items) => "an array of IDs, each a UUID",
                "string" => "an array of strings",
                _ => "an array",
            },
            "array" => "an array",
            "object" => $"an object {{{FieldNames(given)}}}",
            "string" when IsId(given) => "an ID, a UUID",
            "string" => "a string",
            "integer" => "a whole number",
            "number" => "a number",
            "boolean" => "true or false",
            _ => "a value",
        };
    }

    // The kind of value received, and never the value itself.
    private static string Received(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => "an array",
        JsonValueKind.Object => "an object",
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        _ => "null",
    };

    private static IEnumerable<string> Required(JsonElement schema) =>
        schema.TryGetProperty("required", out JsonElement required) ? required.EnumerateArray().Select(r => r.GetString()!) : [];

    private static JsonElement? Field(JsonElement schema, string name, StringComparison comparison)
    {
        foreach (JsonProperty property in Fields(schema))
        {
            if (property.Name.Equals(name, comparison))
            {
                return property.Value;
            }
        }

        return null;
    }

    private static IEnumerable<JsonProperty> Fields(JsonElement schema) =>
        schema.TryGetProperty("properties", out JsonElement properties) ? properties.EnumerateObject() : [];

    private static string FieldNames(JsonElement schema) => string.Join(", ", Fields(schema).Select(p => p.Name));

    private static bool IsId(JsonElement schema) => schema.TryGetProperty("format", out JsonElement format) && format.ValueEquals("uuid");

    private static bool AllowsNull(JsonElement schema) => Types(schema).Contains("null");

    // The one type a schema names besides null, or nothing when it names none.
    private static string TypeOf(JsonElement schema) => Types(schema).FirstOrDefault(t => t != "null") ?? "";

    private static IEnumerable<string> Types(JsonElement schema) =>
        !schema.TryGetProperty("type", out JsonElement type) ? []
        : type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()!)
        : [type.GetString()!];
}
