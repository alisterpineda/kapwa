namespace Kapwa.Core;

public static class Vocabulary
{
    public const string Baptism = "baptism";

    public const string Birth = "birth";

    public const string Confirmation = "confirmation";

    public const string Adopted = "adopted";

    public const string Step = "step";

    public const string Foster = "foster";

    public const string Guardian = "guardian";

    public const string Marriage = "marriage";

    public const string Engagement = "engagement";

    public const string MarriageIntention = "marriage_intention";

    public const string Separation = "separation";

    public const string Divorce = "divorce";

    public const string Annulment = "annulment";

    public const string Partnership = "partnership";

    public const string Residence = "residence";

    public const string Occupation = "occupation";

    public const string Classification = "classification";

    public const string MilitaryService = "military_service";

    public const string Death = "death";

    public const string Burial = "burial";

    public const string Event = "event";

    public const string State = "state";

    public const string Spouse = "spouse";

    public const string Partner = "partner";

    // Two parents of one child whom no fact makes a couple.
    public const string CoParent = "co_parent";

    // What a fact type does to a couple: begins one, ends one, or neither.
    public const string CoupleBegins = "begins";

    public const string CoupleEnds = "ends";

    public const string CoupleNone = "none";

    public const string Civil = "civil";

    public const string Religious = "religious";

    public const string Customary = "customary";

    public const string CivilUnion = "civil_union";

    // The kinds a marriage takes.
    public const string MarriageKindTerms = $"{Civil}, {Religious}, {Customary}, {CivilUnion}";

    public static IReadOnlyList<string> MarriageKinds { get; } = SplitTerms(MarriageKindTerms);

    public const string Subject = "subject";

    public const string Gregorian = "gregorian";

    public const string Exact = "exact";

    public const string About = "about";

    public const string Before = "before";

    public const string After = "after";

    public const string Between = "between";

    public const string Given = "given";

    public const string Middle = "middle";

    public const string Surname = "surname";

    public const string SurnamePrefix = "surname_prefix";

    public const string PaternalSurname = "paternal_surname";

    public const string MaternalSurname = "maternal_surname";

    public const string MarriedSurname = "married_surname";

    public const string ParentChild = "parent_child";

    public const string Child = "child";

    public const string Parent = "parent";

    public const string Unknown = "unknown";

    // A memo's states.
    public const string Open = "open";

    public const string Closed = "closed";

    public const string Challenged = "challenged";
    public const string Disproven = "disproven";
    public const string Male = "male";
    public const string Female = "female";

    public const string Fact = "fact";

    public const string Relationship = "relationship";

    public const string Association = "association";

    // The boxes a fact type uses, named as the web app names them.
    public const string ValueBox = "value";

    public const string MilitaryForceBox = "militaryForce";

    public const string UnitBox = "unit";

    public const string RankBox = "rank";

    // Whether a fact type is about each person on its own, or about a pair of people together.
    public const string Each = "each";

    public const string Pair = "pair";

    public static IReadOnlyList<string> FactKinds { get; } = [Event, State];

    private static readonly string[] EventBoxes = ["date", "place"];

    private static readonly string[] KindEventBoxes = [ValueBox, .. EventBoxes];

    private static readonly string[] ValueAndDateBoxes = [ValueBox, "date"];

    // One definition per fact type: the one place to add a fact type. The type lists below are read from it, in this order.
    public static IReadOnlyList<FactTypeDefinition> FactTypeDefinitions { get; } =
    [
        new(Baptism, Event, EventBoxes, null, null, Each, true, Child, CoupleNone),
        new(Birth, Event, EventBoxes, null, null, Each, true, Child, CoupleNone),
        new(Confirmation, Event, EventBoxes, null, null, Each, true, Subject, CoupleNone),
        new(Marriage, Event, KindEventBoxes, "Kind", MarriageKinds, Pair, false, Spouse, CoupleBegins),
        new(Engagement, Event, EventBoxes, null, null, Pair, false, Partner, CoupleNone),
        new(MarriageIntention, Event, KindEventBoxes, "Kind", null, Pair, false, Partner, CoupleNone),
        new(Separation, Event, EventBoxes, null, null, Pair, false, Spouse, CoupleEnds),
        new(Divorce, Event, EventBoxes, null, null, Pair, false, Spouse, CoupleEnds),
        new(Annulment, Event, EventBoxes, null, null, Pair, false, Spouse, CoupleEnds),
        new(Residence, State, ["place", "date"], null, null, Each, false, Subject, CoupleNone),
        new(Partnership, State, [ValueBox, "place", "date"], "Kind", null, Pair, false, Partner, CoupleBegins),
        new(Occupation, State, ValueAndDateBoxes, "Occupation", null, Each, false, Subject, CoupleNone),
        new(Classification, State, ValueAndDateBoxes, "Classification", null, Each, false, Subject, CoupleNone),
        new(MilitaryService, State, [MilitaryForceBox, UnitBox, RankBox, "place", "date"], null, null, Each, false, Subject, CoupleNone),
        new(Death, Event, KindEventBoxes, "Cause", null, Each, true, Subject, CoupleNone),
        new(Burial, Event, EventBoxes, null, null, Each, true, Subject, CoupleNone),
    ];

    public static IReadOnlyList<string> FactTypes { get; } = [.. FactTypeDefinitions.Select(d => d.Type)];

    public static IReadOnlyList<string> EventFactTypes { get; } = [.. FactTypeDefinitions.Where(d => d.Kind == Event).Select(d => d.Type)];

    public static IReadOnlyList<string> StateFactTypes { get; } = [.. FactTypeDefinitions.Where(d => d.Kind == State).Select(d => d.Type)];

    // The types that begin or end a couple, whose people are spouses or partners.
    public static IReadOnlyList<string> CoupleFactTypes { get; } = [.. FactTypeDefinitions.Where(d => d.Couple != CoupleNone).Select(d => d.Type)];

    // The type lists above written out for the MCP tool descriptions, which take only constants. A test holds them to the definitions.
    public const string FactTypeTerms = $"{Baptism}, {Birth}, {Confirmation}, {Marriage}, {Engagement}, {MarriageIntention}, {Separation}, {Divorce}, {Annulment}, {Residence}, {Partnership}, {Occupation}, {Classification}, {MilitaryService}, {Death}, {Burial}";

    public const string EventFactTypeTerms = $"{Baptism}, {Birth}, {Confirmation}, {Marriage}, {Engagement}, {MarriageIntention}, {Separation}, {Divorce}, {Annulment}, {Death}, {Burial}";

    public const string StateFactTypeTerms = $"{Residence}, {Partnership}, {Occupation}, {Classification}, {MilitaryService}";

    public const string SpouseFactTypeTerms = $"{Marriage}, {Separation}, {Divorce}, {Annulment}";

    public const string PartnerFactTypeTerms = $"{Engagement}, {MarriageIntention}, {Partnership}";

    public const string ValueFactTypeTerms = $"{Marriage}, {MarriageIntention}, {Partnership}, {Occupation}, {Classification}, {Death}";

    // The definition of a fact type, or null for a type the vocabulary does not hold.
    public static FactTypeDefinition? FactTypeDefinitionOf(string type) => FactTypeDefinitions.FirstOrDefault(d => d.Type == type);

    // The type a relationship takes when whoever creates it gives none.
    public const string DefaultRelationshipType = Birth;

    // Whether a fact type records something that happened (event) or something that held for a while (state).
    public static string FactKindOf(string type) => FactTypeDefinitionOf(type)?.Kind ?? State;

    // A fact type in words with its article, for messages: "a marriage", "an engagement", "a marriage intention".
    public static string FactTypeWithArticle(string type)
    {
        string words = type.Replace('_', ' ');
        return ("aeiou".Contains(words.FirstOrDefault()) ? "an " : "a ") + words;
    }

    // Each list below is read from its terms: one constant, so the MCP tool descriptions can list the same terms the server accepts.
    public const string RoleTerms = $"{Child}, {Parent}, {Spouse}, {Partner}, {Subject}";

    public static IReadOnlyList<string> Roles { get; } = SplitTerms(RoleTerms);

    public const string SexTerms = $"{Male}, {Female}, {Unknown}, other";

    public static IReadOnlyList<string> Sexes { get; } = SplitTerms(SexTerms);

    public const string RelationshipTypeTerms = $"{Birth}, {Adopted}, {Foster}, {Step}, {Guardian}, {Unknown}";

    public static IReadOnlyList<string> RelationshipTypes { get; } = SplitTerms(RelationshipTypeTerms);

    public const string RelationshipStatusTerms = $"{Challenged}, {Disproven}";

    // What a relationship's status means, for the MCP tool descriptions: it is optional, and most relationships have none.
    public const string RelationshipStatusMeaning =
        "optional, and left out for a relationship no one doubts: " + Challenged + " when it is in doubt, " + Disproven
        + " when it has been shown wrong, which keeps it on record with its citations and notes but out of every tree, ancestor, descendant, sibling and co-parent read";

    public static IReadOnlyList<string> RelationshipStatuses { get; } = SplitTerms(RelationshipStatusTerms);

    public const string PossibleMatchStatusTerms = Disproven;

    // What a possible match's status means and when the match is followed, for the MCP tool descriptions.
    public const string PossibleMatchStatusMeaning =
        "left out while it is open, and " + Disproven + " when the two have been shown to be different people, which keeps it on record";

    public const string PossibleMatchFollowed = "while it is open and neither of its two people has another open one";

    public static IReadOnlyList<string> PossibleMatchStatuses { get; } = SplitTerms(PossibleMatchStatusTerms);

    public const string MemoStateTerms = $"{Open}, {Closed}";

    public static IReadOnlyList<string> MemoStates { get; } = SplitTerms(MemoStateTerms);

    // What a citation's transcription is, for the MCP tool descriptions.
    public const string TranscriptionMeaning =
        "the record's own words, at most 65536 characters";

    // What a translation's language is, for the MCP tool descriptions and the refusal of any other.
    public const string TranslationLanguageMeaning = "a registered language subtag such as en, es or la, with no script or region";

    public const string CitationNameRoleTerms = "godparent, witness, officiant, other";

    public static IReadOnlyList<string> CitationNameRoles { get; } = SplitTerms(CitationNameRoleTerms);

    public const string AssociationRoleTerms = "friend, neighbour, employer, enslaver, relative, other";

    public static IReadOnlyList<string> AssociationRoles { get; } = SplitTerms(AssociationRoleTerms);

    // The kind of an association line drawn from the role on a citation name.
    public const string CitationRoleAssociation = "citation_role";

    // The side of an association line: held is the person who held the role, about the person it was held towards.
    public const string HeldSide = "held";

    public const string AboutSide = "about";

    public const string NamePartTypeTerms =
        $"title, {Given}, {Middle}, {Surname}, {SurnamePrefix}, {PaternalSurname}, {MaternalSurname}, {MarriedSurname}, suffix, nickname";

    public static IReadOnlyList<string> NamePartTypes { get; } = SplitTerms(NamePartTypeTerms);

    // The surnames that say which surname they are, and so take the place of a plain one.
    public static IReadOnlyList<string> ParticularSurnamePartTypes { get; } = [PaternalSurname, MaternalSurname, MarriedSurname];

    // The parts that are each a surname of their own, as the people list filters by them.
    public static IReadOnlyList<string> WholeSurnamePartTypes { get; } = [Surname, .. ParticularSurnamePartTypes];

    // The parts a name sorts by: the surname parts first, then the given ones.
    public static IReadOnlyList<string> SurnamePartTypes { get; } = [SurnamePrefix, .. WholeSurnamePartTypes];

    public static IReadOnlyList<string> GivenPartTypes { get; } = [Given, Middle];

    // What a person's name is to them: the one they were born with, one taken later, or another they were called by.
    public const string NameTypeTerms = "birth, married, adoptive, religious, also_known_as";

    public static IReadOnlyList<string> NameTypes { get; } = SplitTerms(NameTypeTerms);

    public static IReadOnlyList<string> DateQualifiers { get; } = [Exact, About, Before, After, Between];

    public static IReadOnlyList<string> Calendars { get; } = [Gregorian];

    public const string FamilySearch = "familysearch";

    public const string ExternalIdSystemTerms = FamilySearch;

    // The only form a FamilySearch value takes: a tree person ID as FamilySearch writes it. The web app checks the same pattern
    // and describes the same shape before it sends a value, and a test holds the two to these.
    public const string FamilySearchIdPattern = "^[A-Z0-9]{4}-[A-Z0-9]{3}$";

    public const string FamilySearchIdShape = "four capital letters or digits, a hyphen and three more";

    public const string ExternalIdValueMeaning =
        "a familysearch value is the person's FamilySearch tree ID as FamilySearch writes it, " + FamilySearchIdShape + ", such as LZ6M-QX4, never a link";

    public static IReadOnlyList<string> ExternalIdSystems { get; } = SplitTerms(ExternalIdSystemTerms);

    public const string SearchKindTerms = "person, place, source, repository, file, citation";

    public static IReadOnlyList<string> SearchKinds { get; } = SplitTerms(SearchKindTerms);

    private static string[] SplitTerms(string terms) => terms.Split(", ");
}

// What a fact type is: its kind, the boxes it uses, what its value is called and the terms it takes (null for free text),
// whether it is about each person or a pair, whether that person or pair has it once, and the role a person takes in it.
// A type had once has versions: a later fact of the type about the same person or pair is another account of the first,
// and the first by order is the preferred one. Couple says whether a fact of the type begins a couple, ends one or neither.
public sealed record FactTypeDefinition(
    string Type, string Kind, IReadOnlyList<string> Boxes, string? ValueLabel, IReadOnlyList<string>? ValueTerms, string People, bool Once, string Role, string Couple)
{
    public bool TakesValue => Boxes.Contains(Vocabulary.ValueBox);
}