using Kapwa.Core.Settings;

namespace Kapwa.Core.Reads;

// Masks the fields of a view for an audience that does not read everything. Services do the structural filtering
// (hidden people, cut branches, search matching, limits) in their queries, since those happen before this runs.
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
            PlacePageView place => MaskPlacePage(rules, place),
            CitationView citation => MaskCitation(rules, citation),
            SearchResult search => MaskSearch(rules, search),
            _ => value,
        };
        return (T?)projected;
    }

    // A masked person found in a search or list shows by their masked name, with no written-as name from a citation.
    private static SearchResult MaskSearch(AudienceRules rules, SearchResult search) =>
        search with
        {
            Results = [.. search.Results.Select(h => h with
            {
                LifeStatus = null,
                Untrusted = search.Kind == "person" && rules.MaskedName(h.Id) is { } name ? new UntrustedSearchHit(name.Display) : h.Untrusted,
            })],
        };

    // Only editors and admins read the derived life status.
    private static PersonView? MaskPerson(AudienceRules rules, PersonView person)
    {
        person = person with { LifeStatus = null };
        if (rules.IsHidden(person.Id))
        {
            return null;
        }

        if (rules.MaskedName(person.Id) is { } name)
        {
            person = MaskOwnPage(rules, person, name);
        }

        return MaskAround(rules, person);
    }

    // What a person's page says about other people: their masked names, the shared-fact rule on the facts, and the relatives left with only what the audience may see of them.
    private static PersonView MaskAround(AudienceRules rules, PersonView person)
    {
        bool notes = rules.Settings!.Notes;
        return person with
        {
            Facts = [.. person.Facts.Select(f => ShareFact(rules, f)).OfType<FactView>()],
            Relationships = [.. person.Relationships.Select(r => MaskRelationship(rules, r, notes))],
            Siblings = [.. person.Siblings.Select(s => s with { Person = MaskRelated(rules, s.Person), Through = [.. s.Through.Select(t => t with { Parent = MaskRelated(rules, t.Parent) })] })],
            FamilyEvents = [.. person.FamilyEvents.Where(e => !rules.FactsProtected(e.Person.PersonId)).Select(e => e with { Person = MaskRelated(rules, e.Person) })],
        };
    }

    private static RelationshipView MaskRelationship(AudienceRules rules, RelationshipView relationship, bool notes) =>
        relationship with
        {
            OtherPerson = MaskRelated(rules, relationship.OtherPerson),
            CoParents = [.. relationship.CoParents.Select(c => MaskRelated(rules, c))],
            Untrusted = !notes && rules.IsMasked(relationship.OtherPerson.PersonId) ? new UntrustedRelationshipText(null) : relationship.Untrusted,
        };

    // A relative or participant shown by their masked name; with Facts off their life dates are left out too.
    private static RelatedPersonView MaskRelated(AudienceRules rules, RelatedPersonView person) =>
        rules.MaskedName(person.PersonId) is { } name
            ? person with { Untrusted = new UntrustedName(name.Display), Life = rules.FactsProtected(person.PersonId) ? null : person.Life }
            : person;

    // A tree box or pedigree slot of a masked person: their masked name, and with Facts off nothing drawn from their facts.
    private static TreePersonView MaskTree(AudienceRules rules, TreePersonView person) =>
        MaskBox(rules, person.PersonId) switch
        {
            null => person,
            (UntrustedName name, false) => person with { Untrusted = name },
            (UntrustedName name, true) => person with { Untrusted = name, Life = null, BirthPlace = null, Conclusions = 0, Cited = 0 },
        };

    private static PedigreeSlotView MaskSlot(AudienceRules rules, PedigreeSlotView slot) =>
        MaskBox(rules, slot.PersonId) switch
        {
            null => slot,
            (UntrustedName name, false) => slot with { Untrusted = name },
            (UntrustedName name, true) => slot with { Untrusted = name, Life = null, BirthPlace = null, Conclusions = 0, Cited = 0 },
        };

    // The name a chart box shows for a masked person and whether their facts are protected; null for anyone shown as they are.
    private static (UntrustedName Name, bool FactsProtected)? MaskBox(AudienceRules rules, Guid personId) =>
        rules.MaskedName(personId) is { } name ? (new UntrustedName(name.Display), rules.FactsProtected(personId)) : null;

    private static DescendantView MaskDescendant(AudienceRules rules, DescendantView descendant) =>
        descendant with
        {
            Person = MaskTree(rules, descendant.Person),
            Families = [.. descendant.Families.Select(f => f with
            {
                CoParents = [.. f.CoParents.Select(c => MaskTree(rules, c))],
                Children = [.. f.Children.Select(c => MaskDescendant(rules, c))],
            })],
        };

    // A place page lists no fact with a protected own participant, since the fact's place would give theirs away.
    private static PlacePageView MaskPlacePage(AudienceRules rules, PlacePageView place) =>
        place with
        {
            Facts = [.. place.Facts
                .Where(f => Classify(rules, f.Participants) == FactShare.Whole)
                .Select(f => ShareFact(rules, f))
                .OfType<FactView>()],
        };

    // The facts a citation cites follow the same rule as on a person's page; a cited fact of protected people only is left out.
    private static CitationView MaskCitation(AudienceRules rules, CitationView citation) =>
        citation with
        {
            Names = [.. citation.Names.Select(n => n.Person is null ? n : n with { Person = MaskRelated(rules, n.Person) })],
            Cites = [.. citation.Cites.Select(c => MaskCited(rules, c)).OfType<CitedConclusionView>()],
        };

    private static CitedConclusionView? MaskCited(AudienceRules rules, CitedConclusionView cited)
    {
        CitedFactView? fact = cited.Fact;
        if (fact is not null)
        {
            FactShare share = Classify(rules, fact.Participants);
            if (share == FactShare.Dropped)
            {
                return null;
            }

            fact = fact with
            {
                Participants = MaskParticipants(rules, fact.Participants),
                Untrusted = share == FactShare.Stripped ? new UntrustedFactText(null, null) : fact.Untrusted,
                Date = share == FactShare.Stripped ? null : fact.Date,
                Place = share == FactShare.Stripped ? null : fact.Place,
            };
        }

        return cited with { Persons = [.. cited.Persons.Select(p => MaskRelated(rules, p))], Fact = fact };
    }

    private enum FactShare { Whole, Stripped, Dropped }

    // A fact belongs to its participants in any role but parent: all of them protected drops it, some of them strips it.
    private static FactShare Classify(AudienceRules rules, IReadOnlyList<FactParticipantView> participants)
    {
        List<FactParticipantView> own = [.. participants.Where(p => p.Role != Vocabulary.Parent)];
        int protectedCount = own.Count(p => rules.FactsProtected(p.PersonId));
        return protectedCount == 0 ? FactShare.Whole : protectedCount == own.Count ? FactShare.Dropped : FactShare.Stripped;
    }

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
        [.. participants.Where(p => !rules.IsHidden(p.PersonId)).Select(p => MaskParticipant(rules, p))];

    // A masked person's own page: the masked name and sex, and the rest as the audience's checkboxes allow.
    private static PersonView MaskOwnPage(AudienceRules rules, PersonView person, MaskedPersonName masked)
    {
        AudienceSettings settings = rules.Settings!;
        NameView? preferred = person.Names.FirstOrDefault();
        NameView name = new(
            preferred?.Id ?? Guid.Empty,
            preferred?.Order ?? 0,
            new UntrustedName(masked.Display),
            masked.SortKey,
            []);

        IReadOnlyList<FactView> facts = settings.Facts ? [.. person.Facts.Select(f => MaskFact(f, settings))] : [];
        return person with
        {
            Names = [name],
            Facts = facts,
            Relationships = settings.Relationships
                ? [.. person.Relationships.Select(r => settings.Notes ? r : r with { Untrusted = new UntrustedRelationshipText(null) })]
                : [],
            Siblings = settings.Relationships ? person.Siblings : [],
            FamilyEvents = settings.Relationships ? person.FamilyEvents : [],
            ExternalIds = settings.ExternalIds ? person.ExternalIds : [],
            NamedIn = settings.CitationsInFull ? person.NamedIn : [],
            Photo = settings.Photo ? person.Photo : null,
        };
    }

    // A fact on a masked person's page: notes only with Notes and citation links only with Citations in full.
    private static FactView MaskFact(FactView fact, AudienceSettings settings) =>
        fact with
        {
            Untrusted = settings.Notes ? fact.Untrusted : fact.Untrusted with { Notes = null },
            Citations = settings.CitationsInFull ? fact.Citations : [],
        };

    private static FactParticipantView MaskParticipant(AudienceRules rules, FactParticipantView participant) =>
        rules.MaskedName(participant.PersonId) is { } name
            ? participant with { Untrusted = participant.Untrusted with { NameAsWritten = name.Display }, Life = rules.FactsProtected(participant.PersonId) ? null : participant.Life }
            : participant;
}
