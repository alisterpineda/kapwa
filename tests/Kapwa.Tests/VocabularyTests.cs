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
        Assert.Contains(Vocabulary.ParentChild, Vocabulary.ClaimTypes);
        Assert.DoesNotContain(Vocabulary.ParentChild, Vocabulary.FactTypes);
        Assert.Contains(Vocabulary.Couple, Vocabulary.ClaimTypes);
        Assert.DoesNotContain(Vocabulary.Couple, Vocabulary.FactTypes);
        Assert.Contains(Vocabulary.Marriage, Vocabulary.ClaimTypes);
        Assert.Contains(Vocabulary.Marriage, Vocabulary.FactTypes);
    }

    [GeneratedRegex(@"^\|\s*`([^`]+)`\s*\|")]
    private static partial Regex TableTerm();
}