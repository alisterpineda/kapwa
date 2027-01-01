using System.Text.RegularExpressions;

using Kapwa.Core;

using Xunit;

namespace Kapwa.Tests.Unit;

public partial class VocabularyTests
{
    [Fact]
    public void Each_fact_type_has_one_definition_that_the_type_lists_follow()
    {
        IReadOnlyList<FactTypeDefinition> definitions = Vocabulary.FactTypeDefinitions;

        Assert.Equal(Vocabulary.FactTypes, definitions.Select(d => d.Type));
        Assert.Equal(definitions.Where(d => d.Kind == Vocabulary.Event).Select(d => d.Type), Vocabulary.EventFactTypes);
        Assert.Equal(definitions.Where(d => d.Kind == Vocabulary.State).Select(d => d.Type), Vocabulary.StateFactTypes);
        Assert.Equal(Vocabulary.FactTypes.Count, Vocabulary.EventFactTypes.Count + Vocabulary.StateFactTypes.Count);

        Assert.Equal(Vocabulary.FactTypes, Vocabulary.FactTypeTerms.Split(", "));
        Assert.Equal(Vocabulary.EventFactTypes, Vocabulary.EventFactTypeTerms.Split(", "));
        Assert.Equal(Vocabulary.StateFactTypes, Vocabulary.StateFactTypeTerms.Split(", "));
        Assert.Equal(definitions.Where(d => d.People == Vocabulary.Pair && d.Role == Vocabulary.Spouse).Select(d => d.Type), Vocabulary.SpouseFactTypeTerms.Split(", "));
        Assert.Equal(definitions.Where(d => d.People == Vocabulary.Pair && d.Role == Vocabulary.Partner).Select(d => d.Type), Vocabulary.PartnerFactTypeTerms.Split(", "));
        Assert.Equal(definitions.Where(d => d.TakesValue).Select(d => d.Type), Vocabulary.ValueFactTypeTerms.Split(", "));
        Assert.Equal(Vocabulary.MarriageKinds, Vocabulary.MarriageKindTerms.Split(", "));

        Assert.Null(Vocabulary.FactTypeDefinitionOf("legitimacy"));
        Assert.Null(Vocabulary.FactTypeDefinitionOf("marital_status"));
        Assert.Equal(Vocabulary.Child, Vocabulary.FactTypeDefinitionOf(Vocabulary.Birth)!.Role);
        Assert.Equal(Vocabulary.Child, Vocabulary.FactTypeDefinitionOf(Vocabulary.Baptism)!.Role);
        Assert.Equal(Vocabulary.Event, Vocabulary.FactKindOf(Vocabulary.Burial));
        Assert.Equal(Vocabulary.State, Vocabulary.FactKindOf(Vocabulary.Residence));

        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Birth)!.TakesValue);
        Assert.False(Vocabulary.FactTypeDefinitionOf(Vocabulary.Residence)!.TakesValue);
        Assert.Equal(
            [Vocabulary.Marriage, Vocabulary.MarriageIntention, Vocabulary.Partnership, Vocabulary.Occupation, Vocabulary.Classification, Vocabulary.Death],
            definitions.Where(d => d.TakesValue).Select(d => d.Type));
        Assert.Equal(
            [Vocabulary.Marriage, Vocabulary.Engagement, Vocabulary.MarriageIntention, Vocabulary.Separation, Vocabulary.Divorce, Vocabulary.Annulment, Vocabulary.Partnership],
            definitions.Where(d => d.People == Vocabulary.Pair).Select(d => d.Type));
        Assert.Equal(
            [Vocabulary.Marriage, Vocabulary.Engagement, Vocabulary.MarriageIntention, Vocabulary.Separation, Vocabulary.Divorce, Vocabulary.Annulment, Vocabulary.Residence, Vocabulary.Partnership, Vocabulary.Occupation, Vocabulary.Classification, "military_service"],
            definitions.Where(d => !d.Once).Select(d => d.Type));
        Assert.Null(Vocabulary.FactTypeDefinitionOf("christening"));
        Assert.Equal(Vocabulary.State, Vocabulary.FactKindOf("christening"));
    }

    [Fact]
    public void Military_service_is_a_repeatable_state_of_one_person_with_its_own_boxes()
    {
        FactTypeDefinition? service = Vocabulary.FactTypeDefinitionOf("military_service");

        Assert.NotNull(service);
        Assert.Equal(Vocabulary.State, service.Kind);
        Assert.Equal(Vocabulary.Each, service.People);
        Assert.False(service.Once);
        Assert.Equal(Vocabulary.Subject, service.Role);
        Assert.Equal(Vocabulary.CoupleNone, service.Couple);
        Assert.False(service.TakesValue);
        Assert.Equal(["militaryForce", "unit", "rank", "place", "date"], service.Boxes);
        Assert.Equal(["value", "date"], Vocabulary.FactTypeDefinitionOf(Vocabulary.Occupation)!.Boxes);
    }

    [Fact]
    public void A_fact_type_is_written_in_words_with_its_article()
    {
        Assert.Equal("a marriage", Vocabulary.FactTypeWithArticle(Vocabulary.Marriage));
        Assert.Equal("an engagement", Vocabulary.FactTypeWithArticle(Vocabulary.Engagement));
        Assert.Equal("an annulment", Vocabulary.FactTypeWithArticle(Vocabulary.Annulment));
        Assert.Equal("a marriage intention", Vocabulary.FactTypeWithArticle(Vocabulary.MarriageIntention));
    }

    [Fact]
    public void Couple_types_say_whether_they_begin_or_end_a_couple_and_take_their_roles()
    {
        FactTypeDefinition Of(string type) => Vocabulary.FactTypeDefinitionOf(type)!;

        foreach (string type in new[] { "marriage", "partnership" })
        {
            Assert.Equal(Vocabulary.CoupleBegins, Of(type).Couple);
        }

        foreach (string type in new[] { "separation", "divorce", "annulment" })
        {
            Assert.Equal(Vocabulary.CoupleEnds, Of(type).Couple);
        }

        foreach (string type in new[] { "engagement", "marriage_intention", "birth" })
        {
            Assert.Equal(Vocabulary.CoupleNone, Of(type).Couple);
        }

        foreach (string type in new[] { "marriage", "separation", "divorce", "annulment" })
        {
            Assert.Equal("spouse", Of(type).Role);
            Assert.Equal(Vocabulary.Pair, Of(type).People);
        }

        foreach (string type in new[] { "engagement", "marriage_intention", "partnership" })
        {
            Assert.Equal("partner", Of(type).Role);
            Assert.Equal(Vocabulary.Pair, Of(type).People);
        }

        foreach (string type in new[] { "marriage", "engagement", "marriage_intention", "separation", "divorce", "annulment", "partnership" })
        {
            Assert.False(Of(type).Once, type);
        }

        Assert.True(Of("birth").Once);
        Assert.Equal(["civil", "religious", "customary", "civil_union"], Of("marriage").ValueTerms);
        Assert.Equal(Vocabulary.State, Of("partnership").Kind);
        Assert.Equal(["value", "place", "date"], Of("partnership").Boxes);
        Assert.Equal(["date", "place"], Of("divorce").Boxes);
    }

    [Fact]
    public void The_web_apps_lists_match_the_vocabulary()
    {
        Dictionary<string, IReadOnlyList<string>> expected = new()
        {
            ["namePartTypes"] = Vocabulary.NamePartTypes,
            ["particularSurnamePartTypes"] = Vocabulary.ParticularSurnamePartTypes,
            ["nameTypes"] = Vocabulary.NameTypes,
            ["sexes"] = Vocabulary.Sexes,
            ["citationNameRoles"] = Vocabulary.CitationNameRoles,
            ["associationRoles"] = Vocabulary.AssociationRoles,
            ["externalIdSystems"] = Vocabulary.ExternalIdSystems,
            ["factTypes"] = Vocabulary.FactTypes,
            ["eventFactTypes"] = Vocabulary.EventFactTypes,
            ["parentChildTypes"] = Vocabulary.RelationshipTypes,
            ["parentChildStatuses"] = Vocabulary.RelationshipStatuses,
            ["possibleMatchStatuses"] = Vocabulary.PossibleMatchStatuses,
            ["memoStates"] = Vocabulary.MemoStates,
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
                + $"valueLabel: {(d.ValueLabel is null ? "null" : $"'{d.ValueLabel}'")}, people: '{d.People}', once: {(d.Once ? "true" : "false")}, role: '{d.Role}', "
                + $"valueTerms: {(d.ValueTerms is null ? "null" : $"[{string.Join(", ", d.ValueTerms.Select(t => $"'{t}'"))}]")}, couple: '{d.Couple}' }},")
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

    [Fact]
    public void The_web_app_checks_a_FamilySearch_ID_as_the_server_does()
    {
        string source = File.ReadAllText(
            Path.Combine(RepositoryRoot.Find(), "src", "Kapwa.Web", "src", "app", "persons", "external-ids.ts"));

        Assert.Equal(Vocabulary.FamilySearchIdPattern, WebFamilySearchIdPattern().Match(source).Groups[1].Value);
        Assert.Contains(Vocabulary.FamilySearchIdShape, source);
    }

    [GeneratedRegex(@"const familySearchIdAlone = /(.*)/;")]
    private static partial Regex WebFamilySearchIdPattern();

    [GeneratedRegex(@"export const (\w+)\s*:\s*readonly string\[\]\s*=\s*\[([^\]]*)\]")]
    private static partial Regex WebList();

    [GeneratedRegex(@"'([^']*)'")]
    private static partial Regex QuotedTerm();
}
