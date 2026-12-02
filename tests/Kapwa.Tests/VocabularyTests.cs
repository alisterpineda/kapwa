using System.Text.RegularExpressions;

using Kapwa.Core;

using Xunit;

namespace Kapwa.Tests;

public partial class VocabularyTests
{
    private static readonly Dictionary<string, IReadOnlyList<string>> DocumentedLists = new()
    {
        ["Claim types"] = Vocabulary.ClaimTypes,
        ["Fact types"] = Vocabulary.FactTypes,
        ["Fact kinds"] = Vocabulary.FactKinds,
        ["Marital statuses"] = Vocabulary.MaritalStatuses,
        ["Participant roles"] = Vocabulary.Roles,
        ["Information quality"] = Vocabulary.InformationQualities,
        ["Sex"] = Vocabulary.Sexes,
        ["Living status"] = Vocabulary.LivingStatuses,
        ["Relationship kinds"] = Vocabulary.RelationshipKinds,
        ["Relationship types"] = Vocabulary.RelationshipTypes,
        ["Relationship statuses"] = Vocabulary.RelationshipStatuses,
        ["Identity link confidence"] = Vocabulary.Confidences,
        ["Identity link statuses"] = Vocabulary.IdentityLinkStatuses,
        ["Support stances"] = Vocabulary.Stances,
        ["Support target types"] = Vocabulary.SupportTargetTypes,
        ["Folio sides"] = Vocabulary.FolioSides,
        ["Couple relationship types"] = Vocabulary.CoupleTypes,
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
        Assert.Contains(Vocabulary.ParentChild, Vocabulary.ClaimTypes);
        Assert.DoesNotContain(Vocabulary.ParentChild, Vocabulary.FactTypes);
        Assert.Contains(Vocabulary.Couple, Vocabulary.ClaimTypes);
        Assert.DoesNotContain(Vocabulary.Couple, Vocabulary.FactTypes);
        Assert.Contains(Vocabulary.Marriage, Vocabulary.ClaimTypes);
        Assert.Contains(Vocabulary.Marriage, Vocabulary.FactTypes);
    }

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