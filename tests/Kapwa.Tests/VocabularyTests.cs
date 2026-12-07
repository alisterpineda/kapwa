using System.Text.RegularExpressions;

using Kapwa.Core;

using Xunit;

namespace Kapwa.Tests;

public partial class VocabularyTests
{
    private static readonly Dictionary<string, IReadOnlyList<string>> DocumentedLists = new()
    {
        ["Fact types"] = Vocabulary.FactTypes,
        ["Fact kinds"] = Vocabulary.FactKinds,
        ["Marital statuses"] = Vocabulary.MaritalStatuses,
        ["Participant roles"] = Vocabulary.Roles,
        ["Sex"] = Vocabulary.Sexes,
        ["Living status"] = Vocabulary.LivingStatuses,
        ["Relationship types"] = Vocabulary.RelationshipTypes,
        ["Relationship statuses"] = Vocabulary.RelationshipStatuses,
        ["Folio sides"] = Vocabulary.FolioSides,
        ["Name part types"] = Vocabulary.NamePartTypes,
        ["Date qualifiers"] = Vocabulary.DateQualifiers,
        ["Calendars"] = Vocabulary.Calendars,
        ["External ID systems"] = Vocabulary.ExternalIdSystems,
        ["Search kinds"] = Vocabulary.SearchKinds,
    };

    [Fact]
    public void Vocabulary_document_lists_exactly_the_terms_the_code_accepts()
    {
        string[] lines = File.ReadAllLines(Path.Combine(RepositoryRoot.Find(), "docs", "vocabulary.md"));
        List<string> problems = [];

        foreach ((string heading, IReadOnlyList<string> expected) in DocumentedLists)
        {
            int start = Array.IndexOf(lines, $"## {heading}");
            if (start < 0)
            {
                problems.Add($"Heading '{heading}' is missing.");
                continue;
            }

            List<string> documented = [];
            for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
            {
                Match match = TableTerm().Match(lines[i]);
                if (match.Success)
                {
                    documented.Add(match.Groups[1].Value);
                }
            }

            if (!expected.SequenceEqual(documented))
            {
                problems.Add($"'{heading}' documents [{string.Join(", ", documented)}], code has [{string.Join(", ", expected)}].");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.Equal(Vocabulary.FactTypes.Count, Vocabulary.EventFactTypes.Count + Vocabulary.StateFactTypes.Count);
        CheckFactKinds(lines);
    }

    [Fact]
    public void Each_fact_type_has_one_definition_that_the_type_lists_follow()
    {
        IReadOnlyList<FactTypeDefinition> definitions = Vocabulary.FactTypeDefinitions;

        Assert.Equal(Vocabulary.FactTypes, definitions.Select(d => d.Type));
        Assert.Equal(definitions.Where(d => d.Kind == Vocabulary.Event).Select(d => d.Type), Vocabulary.EventFactTypes);
        Assert.Equal(definitions.Where(d => d.Kind == Vocabulary.State).Select(d => d.Type), Vocabulary.StateFactTypes);

        FactTypeDefinition legitimacy = Vocabulary.FactTypeDefinitionOf(Vocabulary.Legitimacy)!;
        Assert.Equal(Vocabulary.Child, legitimacy.Role);
        Assert.Equal(Vocabulary.State, legitimacy.Kind);
        Assert.Equal(Vocabulary.State, Vocabulary.FactKindOf(Vocabulary.Legitimacy));
        Assert.Equal(Vocabulary.Event, Vocabulary.FactKindOf(Vocabulary.Burial));

        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Birth)!.TakesValue);
        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Residence)!.TakesValue);
        Assert.All(
            [Vocabulary.Death, Vocabulary.Legitimacy, Vocabulary.Occupation, Vocabulary.MaritalStatus],
            type => Assert.True(Vocabulary.FactTypeDefinitionOf(type)!.TakesValue, $"{type} takes no value."));

        Assert.Equal(Vocabulary.MaritalStatuses, Vocabulary.FactTypeDefinitionOf(Vocabulary.MaritalStatus)!.ValueTerms);
        Assert.Equal([Vocabulary.Marriage], definitions.Where(d => d.People == Vocabulary.Pair).Select(d => d.Type));
        Assert.Null(Vocabulary.FactTypeDefinitionOf("christening"));
        Assert.Equal(Vocabulary.State, Vocabulary.FactKindOf("christening"));
    }

    [Fact]
    public void The_web_apps_lists_match_the_vocabulary()
    {
        Dictionary<string, IReadOnlyList<string>> expected = new()
        {
            ["namePartTypes"] = Vocabulary.NamePartTypes,
            ["sexes"] = Vocabulary.Sexes,
            ["livingStatuses"] = Vocabulary.LivingStatuses,
            ["factTypes"] = Vocabulary.FactTypes,
            ["eventFactTypes"] = Vocabulary.EventFactTypes,
            ["maritalStatuses"] = Vocabulary.MaritalStatuses,
            ["parentChildTypes"] = Vocabulary.RelationshipTypes,
            ["parentChildStatuses"] = Vocabulary.RelationshipStatuses,
            ["folioSides"] = Vocabulary.FolioSides,
        };
        string source = File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "src", "app", "core", "vocabulary.ts"));

        Dictionary<string, string[]> exported = WebList().Matches(source)
            .ToDictionary(m => m.Groups[1].Value, m => QuotedTerm().Matches(m.Groups[2].Value).Select(t => t.Groups[1].Value).ToArray());

        Assert.Equal(expected.Keys.Order(), exported.Keys.Order());
        foreach ((string name, IReadOnlyList<string> terms) in expected)
        {
            Assert.True(terms.SequenceEqual(exported[name]), $"'{name}' lists [{string.Join(", ", exported[name])}], Vocabulary has [{string.Join(", ", terms)}].");
        }
    }

    [Fact]
    public void The_web_apps_fact_type_table_matches_the_vocabulary()
    {
        string[] expected = Vocabulary.FactTypeDefinitions
            .Select(d => $"  {{ type: '{d.Type}', kind: '{d.Kind}', boxes: [{string.Join(", ", d.Boxes.Select(b => $"'{b}'"))}], "
                + $"valueLabel: {(d.ValueLabel is null ? "null" : $"'{d.ValueLabel}'")}, people: '{d.People}', role: '{d.Role}' }},")
            .ToArray();
        string[] lines = File.ReadAllLines(Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "src", "app", "core", "vocabulary.ts"));

        int start = Array.IndexOf(lines, "export const factTypeDefinitions: readonly FactTypeDefinition[] = [");
        Assert.True(start >= 0, "vocabulary.ts has no factTypeDefinitions table.");
        string[] table = lines.Skip(start + 1).TakeWhile(line => line != "];").ToArray();

        for (int i = 0; i < Math.Max(expected.Length, table.Length); i++)
        {
            string? want = i < expected.Length ? expected[i] : null;
            string? have = i < table.Length ? table[i] : null;
            Assert.True(want == have, $"factTypeDefinitions line {i + 1} is '{have}', Vocabulary has '{want}'.");
        }
    }

    [GeneratedRegex(@"export const (\w+)\s*:\s*readonly string\[\]\s*=\s*\[([^\]]*)\]")]
    private static partial Regex WebList();

    [GeneratedRegex(@"'([^']*)'")]
    private static partial Regex QuotedTerm();

    private static void CheckFactKinds(string[] lines)
    {
        int start = Array.IndexOf(lines, "## Fact types");
        Assert.True(start >= 0);
        Dictionary<string, string> documented = [];
        for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
        {
            Match match = FactTypeRow().Match(lines[i]);
            if (match.Success)
            {
                documented[match.Groups[1].Value] = match.Groups[2].Value;
            }
        }

        foreach (string type in Vocabulary.FactTypes)
        {
            Assert.True(documented.TryGetValue(type, out string? kind), $"Fact type '{type}' has no Kind cell.");
            Assert.Equal(Vocabulary.FactKindOf(type), kind);
        }
    }

    [GeneratedRegex(@"^\|\s*`([^`]+)`\s*\|[^|]*\|\s*`?(\w+)`?\s*\|\s*$")]
    private static partial Regex FactTypeRow();

    [GeneratedRegex(@"^\|\s*`([^`]+)`\s*\|")]
    private static partial Regex TableTerm();
}