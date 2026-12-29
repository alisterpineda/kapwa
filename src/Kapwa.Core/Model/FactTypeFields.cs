using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kapwa.Core.Model;

// The free-text fields only some fact types take, stored as one JSON column. A type's boxes say which it takes.
// A fact with none of them has no record at all, so two facts without any compare the same.
public sealed record FactTypeFields(
    [property: JsonPropertyName("militaryForce"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MilitaryForce = null,
    [property: JsonPropertyName("unit"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Unit = null,
    [property: JsonPropertyName("rank"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Rank = null)
{
    // The fields given, an empty one as none; null when none is given.
    public static FactTypeFields? Of(string? militaryForce, string? unit, string? rank)
    {
        static string? Given(string? text) => string.IsNullOrEmpty(text) ? null : text;

        FactTypeFields fields = new(Given(militaryForce), Given(unit), Given(rank));
        return fields == new FactTypeFields() ? null : fields;
    }

    // Each field given: its box, what a message calls it and its text.
    public IEnumerable<(string Box, string Name, string Text)> Given()
    {
        if (MilitaryForce is not null)
        {
            yield return (Vocabulary.MilitaryForceBox, "military force", MilitaryForce);
        }

        if (Unit is not null)
        {
            yield return (Vocabulary.UnitBox, "unit", Unit);
        }

        if (Rank is not null)
        {
            yield return (Vocabulary.RankBox, "rank", Rank);
        }
    }

    internal static string ToJson(FactTypeFields fields) => JsonSerializer.Serialize(fields);

    internal static FactTypeFields FromJson(string json) => JsonSerializer.Deserialize<FactTypeFields>(json)!;
}
