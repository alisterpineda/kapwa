using System.Text.Json;

namespace Kapwa.Core.Writes;

// What an audit row holds of a record before or after a write: the values of its properties as JSON, each under the property's
// camelCase name.
internal static class AuditValues
{
    public static string Write(IEnumerable<(string Property, object? Value)> values) =>
        JsonSerializer.Serialize(values.ToDictionary(v => NameOf(v.Property), v => v.Value));

    // The value of the property with the name, which the values must hold.
    public static JsonElement Read(string values, string property) =>
        JsonSerializer.Deserialize<JsonElement>(values).GetProperty(NameOf(property));

    private static string NameOf(string property) => JsonNamingPolicy.CamelCase.ConvertName(property);
}
