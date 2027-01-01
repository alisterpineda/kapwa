namespace Kapwa.Core.Reads;

// Masks the fields of a view for an audience that does not read everything. Services do the structural filtering
// (search matching, limits, the facts a place counts) in their queries, since those happen before this runs.
public class MaskingReadProjection : IReadProjection
{
    public T? Project<T>(AudienceRules rules, T value)
    {
        if (rules.Actor.Audience == Audience.Full)
        {
            return value;
        }

        object? projected = value switch
        {
            PersonView person => MaskPerson(rules, person),
            PedigreeView pedigree => pedigree with { Slots = [.. pedigree.Slots.Select(s => MaskSlot(rules, s))] },
            DescendantsView descendants => descendants with { Root = MaskDescendant(rules, descendants.Root) },
            KinshipView kinship => kinship with { People = [.. kinship.People.Select(p => MaskKin(rules, p))] },
            TreeSiblingsView siblings => siblings with { Children = [.. siblings.Children.Select(c => MaskTree(rules, c))] },
            PlaceWithFactsView place => MaskPlaceWithFacts(rules, place),
            PlaceFactsResult facts => facts with { Results = MaskPlaceFacts(rules, facts.Results) },
            CitationView citation => MaskCitation(rules, citation),
            SourcePageView source => source with { Files = rules.ShowsSourceFiles ? source.Files : [] },
            MediaView media => MaskMedia(rules, media),
            SearchResult search => MaskSearch(rules, search),
            MemoView memo => MaskMemo(rules, memo),
            PreferencesView preferences => MaskPreferences(rules, preferences),
            _ => value,
        };
        return (T?)projected;
    }

    // A source file the audience may not read is withheld whole, so its bytes are never opened.
    private static MediaView? MaskMedia(AudienceRules rules, MediaView media) =>
        media.SourceId is not null && !rules.ShowsSourceFiles ? null : media;

    // The person a user says they are by their masked name, as any other relative, and the people they may be as a search's.
    private static PreferencesView MaskPreferences(AudienceRules rules, PreferencesView preferences) =>
        preferences with
        {
            Self = preferences.Self with
            {
                Person = preferences.Self.Person is { } person ? MaskRelated(rules, person) : null,
                Suggestion = preferences.Self.Suggestion is { } suggestion
                    ? suggestion with { People = [.. suggestion.People.Select(h => MaskHit(rules, h, ofPerson: true))] }
                    : null,
            },
        };

    // A memo's people by their masked names. The read has already dropped and stripped its facts, which takes their roles.
    private static MemoView MaskMemo(AudienceRules rules, MemoView memo) =>
        memo with
        {
            People = [.. memo.People.Select(p => p with { Person = MaskRelated(rules, p.Person) })],
            Facts = [.. memo.Facts.Select(f => f with { Participants = [.. f.Participants.Select(p => MaskRelated(rules, p))] })],
            Relationships = [.. memo.Relationships.Select(r => r with { Parent = MaskRelated(rules, r.Parent), Child = MaskRelated(rules, r.Child) })],
        };

    // A masked person found in a search or list shows by their masked name, with no written-as name from a citation, and
    // without dates, a baptism's and a burial's among them. The parents of anyone found always show, a masked one by their masked name and without dates.
    private static SearchResult MaskSearch(AudienceRules rules, SearchResult search) =>
        search with { Results = [.. search.Results.Select(h => MaskHit(rules, h, ofPerson: search.Kind == "person"))] };

    private static SearchHit MaskHit(AudienceRules rules, SearchHit hit, bool ofPerson) =>
        hit with
        {
            LifeStatus = null,
            Untrusted = ofPerson && rules.MaskedName(hit.Id) is { } name ? new UntrustedSearchHit(name.Display) : hit.Untrusted,
            Life = rules.IsMasked(hit.Id) ? null : hit.Life,
            Baptism = rules.IsMasked(hit.Id) ? null : hit.Baptism,
            Burial = rules.IsMasked(hit.Id) ? null : hit.Burial,
            Parents = hit.Parents?.Select(p => MaskRelated(rules, p)).ToList(),
        };

    // Only viewers, editors and admins read the derived life status.
    private static PersonView MaskPerson(AudienceRules rules, PersonView person)
    {
        person = person with { LifeStatus = null };
        // Worked out before a masked person's own facts are taken from their page.
        IReadOnlyList<CoupleView> couples = MaskCouples(rules, person);
        if (rules.MaskedName(person.Id) is { } name)
        {
            person = MaskOwnPage(person, name);
        }

        return MaskAround(rules, person) with { Couples = couples };
    }

    // What a person's page says about other people: their masked names, the shared-fact rule on the facts, and the relatives left with only what the audience may see of them.
    private static PersonView MaskAround(AudienceRules rules, PersonView person) =>
        person with
        {
            Facts = [.. person.Facts.Select(f => ShareFact(rules, f)).OfType<FactView>()],
            Relationships = [.. person.Relationships.Select(r => MaskRelationship(rules, r))],
            Siblings = [.. person.Siblings.Select(s => s with { Person = MaskRelated(rules, s.Person), Through = [.. s.Through.Select(t => t with { Parent = MaskRelated(rules, t.Parent) })] })],
            FamilyEvents = [.. person.FamilyEvents.Where(e => !rules.IsMasked(e.Person.PersonId)).Select(e => e with { Person = MaskRelated(rules, e.Person) })],
            Associations = [.. person.Associations.Select(a => MaskAssociation(rules, a))],
            // Who a masked person may be says who they are, so the match is left out whole.
            PossibleMatches = [.. person.PossibleMatches.Where(m => !rules.IsMasked(m.OtherPerson.PersonId))],
        };

    // A line by its people's masked names, with the names a citation writes as they are. An association record is masked as a
    // relationship is: its other person by their masked name, and its notes left out when that person is masked.
    private static AssociationView MaskAssociation(AudienceRules rules, AssociationView association)
    {
        if (association.OtherPerson is { } other)
        {
            return association with
            {
                OtherPerson = MaskRelated(rules, other),
                Untrusted = rules.IsMasked(other.PersonId) ? association.Untrusted with { Notes = null } : association.Untrusted,
            };
        }

        return association with
        {
            About = [.. association.About.Select(p => MaskRelated(rules, p))],
            Names = [.. association.Names.Select(n => n with { Person = n.Person is null ? null : MaskRelated(rules, n.Person) })],
        };
    }

    // A couple's other person by their masked name, and each mark as the shared-fact rule leaves its fact: a stripped fact's mark keeps
    // its type and loses its date and kind, a fact not on the page drops its mark, and a couple left with no mark is dropped.
    private static IReadOnlyList<CoupleView> MaskCouples(AudienceRules rules, PersonView person)
    {
        Dictionary<Guid, FactView> facts = person.Facts.ToDictionary(f => f.Id);
        return [.. person.Couples
            .Select(c => c with { Person = MaskRelated(rules, c.Person), Marks = [.. c.Marks.Select(m => MaskMark(rules, m, facts)).OfType<CoupleMarkView>()] })
            .Where(c => c.Marks.Count > 0)
            .Select(c => c with { FactIds = [.. c.Marks.Select(m => m.FactId)] })];
    }

    private static CoupleMarkView? MaskMark(AudienceRules rules, CoupleMarkView mark, Dictionary<Guid, FactView> facts) =>
        !facts.TryGetValue(mark.FactId, out FactView? fact)
            ? null
            : Classify(rules, fact.Participants) switch
            {
                FactShare.Dropped => null,
                FactShare.Stripped => StripMark(mark),
                _ => mark,
            };

    // A mark whose fact the shared-fact rule strips: its type stays, its date and kind go.
    private static CoupleMarkView StripMark(CoupleMarkView mark) => mark with { Date = null, Untrusted = new UntrustedMarkText(null) };

    private static RelationshipView MaskRelationship(AudienceRules rules, RelationshipView relationship) =>
        relationship with
        {
            OtherPerson = MaskRelated(rules, relationship.OtherPerson),
            CoParents = [.. relationship.CoParents.Select(c => MaskRelated(rules, c))],
            Untrusted = rules.IsMasked(relationship.OtherPerson.PersonId) ? new UntrustedRelationshipText(null) : relationship.Untrusted,
        };

    // A relative or participant shown by their masked name, without life dates.
    internal static RelatedPersonView MaskRelated(AudienceRules rules, RelatedPersonView person) =>
        rules.MaskedName(person.PersonId) is { } name
            ? person with { Untrusted = new UntrustedName(name.Display), Life = null }
            : person;

    // A tree box of a masked person: their masked name, with no life dates, birthplace or photo.
    private static TreePersonView MaskTree(AudienceRules rules, TreePersonView person) =>
        rules.MaskedName(person.PersonId) is { } name
            ? person with { Untrusted = new UntrustedName(name.Display), Life = null, BirthPlace = null, PhotoKey = null }
            : person;

    // A masked person on a line between two others, as a tree box is masked.
    private static KinshipPersonView MaskKin(AudienceRules rules, KinshipPersonView person) =>
        rules.MaskedName(person.PersonId) is { } name
            ? person with { Untrusted = new UntrustedName(name.Display), Life = null, PhotoKey = null }
            : person;

    // A pedigree slot of a masked person, as a tree box is masked.
    private static PedigreeSlotView MaskSlot(AudienceRules rules, PedigreeSlotView slot) =>
        rules.MaskedName(slot.PersonId) is { } name
            ? slot with { Untrusted = new UntrustedName(name.Display), Life = null, BirthPlace = null, PhotoKey = null }
            : slot;

    // A couple's marks follow the shared-fact rule on its two people: with one of them masked each mark keeps its type
    // and loses its date and kind, and with both masked the marks are dropped. A couple of two masked people stays
    // while children hang under it, and is left out when it has none, as the person page leaves it out.
    private static DescendantView MaskDescendant(AudienceRules rules, DescendantView descendant) =>
        descendant with
        {
            Person = MaskTree(rules, descendant.Person),
            Families = [.. descendant.Families
                .Where(f => f.Couple is null || f.Children.Count > 0 || !CoupleMasked(rules, descendant, f))
                .Select(f => f with
                {
                    CoParents = [.. f.CoParents.Select(c => MaskTree(rules, c))],
                    Children = [.. f.Children.Select(c => MaskDescendant(rules, c))],
                    Couple = f.Couple is { } couple ? MaskDescentCouple(rules, couple, CouplePeople(descendant, f)) : null,
                })],
        };

    private static IReadOnlyList<Guid> CouplePeople(DescendantView descendant, DescentFamilyView family) =>
        [descendant.Person.PersonId, .. family.CoParents.Select(c => c.PersonId)];

    private static bool CoupleMasked(AudienceRules rules, DescendantView descendant, DescentFamilyView family) =>
        rules.ShareOf(CouplePeople(descendant, family)) == FactShare.Dropped;

    private static DescentCoupleView MaskDescentCouple(AudienceRules rules, DescentCoupleView couple, IReadOnlyList<Guid> people) =>
        rules.ShareOf(people) switch
        {
            FactShare.Dropped => couple with { Marks = [] },
            FactShare.Stripped => couple with { Marks = [.. couple.Marks.Select(StripMark)] },
            _ => couple,
        };

    private static PlaceWithFactsView MaskPlaceWithFacts(AudienceRules rules, PlaceWithFactsView place) =>
        place with { Facts = MaskPlaceFacts(rules, place.Facts) };

    // A place page lists no fact with a masked own participant, since the fact's place would give theirs away.
    private static IReadOnlyList<FactView> MaskPlaceFacts(AudienceRules rules, IReadOnlyList<FactView> facts) =>
        [.. facts
            .Where(f => Classify(rules, f.Participants) == FactShare.Whole)
            .Select(f => ShareFact(rules, f))
            .OfType<FactView>()];

    // A citation reads as written. What it shows from a person's record is masked: the person a name is linked to by their
    // masked name, and the facts and relationships it cites as on a person's page.
    private static CitationView MaskCitation(AudienceRules rules, CitationView citation) =>
        citation with
        {
            Names = [.. citation.Names.Select(n => MaskCitationName(rules, n))],
            Cites = [.. citation.Cites.Select(c => MaskCited(rules, c)).OfType<CitedView>()],
        };

    private static CitationNameView MaskCitationName(AudienceRules rules, CitationNameView name) =>
        name.Person is not { } person ? name : name with { Person = MaskRelated(rules, person) };

    private static CitedView? MaskCited(AudienceRules rules, CitedView cited)
    {
        CitedFactView? fact = cited.Fact;
        if (fact is not null)
        {
            FactShare share = Classify(rules, fact.Participants);
            if (share == FactShare.Dropped)
            {
                return null;
            }

            fact = fact with { Participants = MaskParticipants(rules, fact.Participants) };
            if (share == FactShare.Stripped)
            {
                fact = fact with { Untrusted = new UntrustedFactText(null, null), Date = null, Place = null };
            }
        }

        // The notes of a cited relationship or association are left out when either of its people is masked.
        bool ofMasked = cited.Persons.Any(p => rules.IsMasked(p.PersonId));
        CitedRelationshipView? relationship = cited.Relationship;
        if (relationship is not null && ofMasked)
        {
            relationship = relationship with { Untrusted = new UntrustedRelationshipText(null) };
        }

        CitedAssociationView? association = cited.Association;
        if (association is not null && ofMasked)
        {
            association = association with { Untrusted = new UntrustedAssociationNotes(null) };
        }

        return cited with
        {
            Persons = [.. cited.Persons.Select(p => MaskRelated(rules, p))],
            Fact = fact,
            Relationship = relationship,
            Association = association,
        };
    }

    private static FactShare Classify(AudienceRules rules, IReadOnlyList<FactParticipantView> participants) =>
        rules.ShareOf(participants.Select(p => (p.PersonId, p.Role)));

    private static FactView? ShareFact(AudienceRules rules, FactView fact)
    {
        FactShare share = Classify(rules, fact.Participants);
        if (share == FactShare.Dropped)
        {
            return null;
        }

        FactView masked = fact with { Participants = MaskParticipants(rules, fact.Participants) };
        return share == FactShare.Stripped
            ? masked with { Date = null, Place = null, Untrusted = new UntrustedFactText(null, null) }
            : masked;
    }

    private static IReadOnlyList<FactParticipantView> MaskParticipants(AudienceRules rules, IReadOnlyList<FactParticipantView> participants) =>
        [.. participants.Select(p => MaskParticipant(rules, p))];

    // A masked person's own page: the masked name and sex, their family ties and association records without notes or
    // citations, and nothing of their facts, photo, notes, external IDs, possible matches or the citations naming them.
    private static PersonView MaskOwnPage(PersonView person, MaskedPersonName masked)
    {
        NameView? preferred = person.Names.FirstOrDefault();
        NameView name = new(
            preferred?.Id ?? Guid.Empty,
            preferred?.Order ?? 0,
            null,
            new UntrustedName(masked.Display),
            masked.SortKey,
            []);

        return person with
        {
            Names = [name],
            Facts = [],
            Relationships = [.. person.Relationships.Select(r => r with { Citations = [], Untrusted = new UntrustedRelationshipText(null) })],
            ExternalIds = [],
            NamedIn = [],
            // The lines drawn from citation roles come from the citations naming them.
            Associations = [.. person.Associations
                .Where(a => a.Kind != Vocabulary.CitationRoleAssociation)
                .Select(a => a with { Citations = [], Untrusted = a.Untrusted with { Notes = null } })],
            PossibleMatches = [],
            Photo = null,
            Untrusted = new UntrustedPersonText(null),
            Masked = true,
        };
    }

    private static FactParticipantView MaskParticipant(AudienceRules rules, FactParticipantView participant) =>
        rules.MaskedName(participant.PersonId) is { } name
            ? participant with { Untrusted = participant.Untrusted with { NameAsWritten = name.Display }, Life = null }
            : participant;
}
