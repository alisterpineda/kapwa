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
        ["Participant roles"] = Vocabulary.Roles,
        ["Sex"] = Vocabulary.Sexes,
        ["Living status"] = Vocabulary.LivingStatuses,
        ["Relationship types"] = Vocabulary.RelationshipTypes,
        ["Relationship statuses"] = Vocabulary.RelationshipStatuses,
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

        Assert.Null(Vocabulary.FactTypeDefinitionOf("legitimacy"));
        Assert.Null(Vocabulary.FactTypeDefinitionOf("marital_status"));
        Assert.Equal(Vocabulary.Child, Vocabulary.FactTypeDefinitionOf(Vocabulary.Birth)!.Role);
        Assert.Equal(Vocabulary.Child, Vocabulary.FactTypeDefinitionOf(Vocabulary.Baptism)!.Role);
        Assert.Equal(Vocabulary.Event, Vocabulary.FactKindOf(Vocabulary.Burial));
        Assert.Equal(Vocabulary.State, Vocabulary.FactKindOf(Vocabulary.Residence));

        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Birth)!.TakesValue);
        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Residence)!.TakesValue);
        Assert.Equal([Vocabulary.Occupation, Vocabulary.Death], definitions.Where(d => d.TakesValue).Select(d => d.Type));
        Assert.Equal([Vocabulary.Marriage], definitions.Where(d => d.People == Vocabulary.Pair).Select(d => d.Type));
        Assert.Equal([Vocabulary.Residence, Vocabulary.Occupation], definitions.Where(d => !d.Once).Select(d => d.Type));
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
            ["parentChildTypes"] = Vocabulary.RelationshipTypes,
            ["parentChildStatuses"] = Vocabulary.RelationshipStatuses,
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
                + $"valueLabel: {(d.ValueLabel is null ? "null" : $"'{d.ValueLabel}'")}, people: '{d.People}', once: {(d.Once ? "true" : "false")}, role: '{d.Role}' }},")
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
        Dictionary<string, (string, string)> documented = [];
        for (int i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
        {
            Match match = FactTypeRow().Match(lines[i]);
            if (match.Success)
            {
                documented[match.Groups[1].Value] = (match.Groups[2].Value, match.Groups[3].Value);
            }
        }

        foreach (FactTypeDefinition definition in Vocabulary.FactTypeDefinitions)
        {
            Assert.True(documented.TryGetValue(definition.Type, out (string Kind, string Once) row), $"Fact type '{definition.Type}' has no Kind and Once cells.");
            Assert.Equal(definition.Kind, row.Kind);
            Assert.Equal(definition.Once ? "yes" : "no", row.Once);
        }
    }

    [GeneratedRegex(@"^\|\s*`([^`]+)`\s*\|[^|]*\|\s*`?(\w+)`?\s*\|\s*(yes|no)\s*\|\s*$")]
    private static partial Regex FactTypeRow();

    [GeneratedRegex(@"^\|\s*`([^`]+)`\s*\|")]
    private static partial Regex TableTerm();
}