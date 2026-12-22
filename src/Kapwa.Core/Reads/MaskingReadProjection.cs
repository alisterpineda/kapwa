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
            TreeSiblingsView siblings => siblings with { Children = [.. siblings.Children.Select(c => MaskTree(rules, c))] },
            PlacePageView place => MaskPlacePage(rules, place),
            CitationView citation => MaskCitation(rules, citation),
            CitationListResult list => list with { Results = [.. list.Results.Select(i => MaskListItem(rules, i))] },
            SourcePageView source => source with
            {
                Files = rules.ShowsSourceFiles ? source.Files : [],
                Citations = [.. source.Citations.Select(i => MaskListItem(rules, i))],
            },
            MediaView media => MaskMedia(rules, media),
            SearchResult search => MaskSearch(rules, search),
            _ => value,
        };
        return (T?)projected;
    }

    // The image of a masked citation and a source file the audience may not read are withheld whole, so their bytes are never opened.
    private static MediaView? MaskMedia(AudienceRules rules, MediaView media) =>
        (media.CitationId is { } citationId && rules.CitationMasked(citationId)) || (media.SourceId is not null && !rules.ShowsSourceFiles)
            ? null
            : media;

    // A masked person found in a search or list shows by their masked name, with no written-as name from a citation; their dates and
    // parents, and a parent of anyone found, show only as far as the audience may follow them.
    private static SearchResult MaskSearch(AudienceRules rules, SearchResult search) =>
        search with
        {
            Results = [.. search.Results.Select(h => h with
            {
                LifeStatus = null,
                Untrusted = search.Kind == "person" && rules.MaskedName(h.Id) is { } name ? new UntrustedSearchHit(name.Display) : h.Untrusted,
                Life = rules.FactsProtected(h.Id) ? null : h.Life,
                Parents = rules.Unlinked(h.Id) ? null : h.Parents?.Where(p => !rules.Unlinked(p.PersonId)).Select(p => MaskRelated(rules, p)).ToList(),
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
            NamedIn = [.. person.NamedIn.Select(n => rules.CitationMasked(n.CitationId) ? n with { Untrusted = n.Untrusted with { Notes = null }, RecordDate = null } : n)],
            Relationships = [.. person.Relationships.Select(r => MaskRelationship(rules, r, notes))],
            Siblings = [.. person.Siblings.Select(s => s with { Person = MaskRelated(rules, s.Person), Through = [.. s.Through.Select(t => t with { Parent = MaskRelated(rules, t.Parent) })] })],
            FamilyEvents = [.. person.FamilyEvents.Where(e => !rules.FactsProtected(e.Person.PersonId)).Select(e => e with { Person = MaskRelated(rules, e.Person) })],
            Couples = MaskCouples(rules, person),
            Associations = [.. person.Associations.Select(a => MaskAssociation(rules, a, notes))],
        };
    }

    // A line by its people's masked names; on a masked citation the name it writes for a linked person is their masked one.
    // The read leaves out a masked citation's date itself, before ordering the lines. An association record is masked as a
    // relationship is: its other person by their masked name, its citations each as the audience may read them, and its notes
    // left out with Notes off when the other person is masked.
    private static AssociationView MaskAssociation(AudienceRules rules, AssociationView association, bool notes)
    {
        if (association.OtherPerson is { } other)
        {
            return association with
            {
                OtherPerson = MaskRelated(rules, other),
                Citations = [.. association.Citations.Select(c => MaskLink(rules, c))],
                Untrusted = !notes && rules.IsMasked(other.PersonId) ? association.Untrusted with { Notes = null } : association.Untrusted,
            };
        }

        bool citationMasked = association.CitationId is { } citationId && rules.CitationMasked(citationId);
        return association with
        {
            About = [.. association.About.Select(p => MaskRelated(rules, p))],
            Names = [.. association.Names.Select(n => n with
            {
                Person = n.Person is null ? null : MaskRelated(rules, n.Person),
                Untrusted = citationMasked && n.Person is not null ? new UntrustedName(rules.MaskedCitationName(n.Person.PersonId) ?? n.Untrusted.NameAsWritten) : n.Untrusted,
            })],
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

    private static RelationshipView MaskRelationship(AudienceRules rules, RelationshipView relationship, bool notes) =>
        relationship with
        {
            OtherPerson = MaskRelated(rules, relationship.OtherPerson),
            CoParents = [.. relationship.CoParents.Select(c => MaskRelated(rules, c))],
            Citations = [.. relationship.Citations.Select(c => MaskLink(rules, c))],
            Untrusted = !notes && rules.IsMasked(relationship.OtherPerson.PersonId) ? new UntrustedRelationshipText(null) : relationship.Untrusted,
        };

    // A relative or participant shown by their masked name; with Facts off their life dates are left out too.
    private static RelatedPersonView MaskRelated(AudienceRules rules, RelatedPersonView person) =>
        rules.MaskedName(person.PersonId) is { } name
            ? person with { Untrusted = new UntrustedName(name.Display), Life = rules.FactsProtected(person.PersonId) ? null : person.Life }
            : person;

    // A tree box or pedigree slot of a masked person: their masked name, with Facts off nothing drawn from their facts,
    // and with Photo off no photo.
    private static TreePersonView MaskTree(AudienceRules rules, TreePersonView person) =>
        (MaskBox(rules, person.PersonId) switch
        {
            null => person,
            (UntrustedName name, false) => person with { Untrusted = name },
            (UntrustedName name, true) => person with { Untrusted = name, Life = null, BirthPlace = null },
        }) with { PhotoKey = rules.PhotoProtected(person.PersonId) ? null : person.PhotoKey };

    private static PedigreeSlotView MaskSlot(AudienceRules rules, PedigreeSlotView slot) =>
        (MaskBox(rules, slot.PersonId) switch
        {
            null => slot,
            (UntrustedName name, false) => slot with { Untrusted = name },
            (UntrustedName name, true) => slot with { Untrusted = name, Life = null, BirthPlace = null },
        }) with { PhotoKey = rules.PhotoProtected(slot.PersonId) ? null : slot.PhotoKey };

    // The name a chart box shows for a masked person and whether their facts are protected; null for anyone shown as they are.
    private static (UntrustedName Name, bool FactsProtected)? MaskBox(AudienceRules rules, Guid personId) =>
        rules.MaskedName(personId) is { } name ? (new UntrustedName(name.Display), rules.FactsProtected(personId)) : null;

    // A couple's marks follow the shared-fact rule on its two people: with one of them protected each mark keeps its type
    // and loses its date and kind, and with both protected the marks are dropped. A couple of two protected people stays
    // while children hang under it, and is left out when it has none, as the person page leaves it out.
    private static DescendantView MaskDescendant(AudienceRules rules, DescendantView descendant) =>
        descendant with
        {
            Person = MaskTree(rules, descendant.Person),
            Families = [.. descendant.Families
                .Where(f => f.Couple is null || f.Children.Count > 0 || !CoupleProtected(rules, descendant, f))
                .Select(f => f with
                {
                    CoParents = [.. f.CoParents.Select(c => MaskTree(rules, c))],
                    Children = [.. f.Children.Select(c => MaskDescendant(rules, c))],
                    Couple = f.Couple is { } couple ? MaskDescentCouple(rules, couple, CouplePeople(descendant, f)) : null,
                })],
        };

    private static IReadOnlyList<Guid> CouplePeople(DescendantView descendant, DescentFamilyView family) =>
        [descendant.Person.PersonId, .. family.CoParents.Select(c => c.PersonId)];

    private static bool CoupleProtected(AudienceRules rules, DescendantView descendant, DescentFamilyView family) =>
        CouplePeople(descendant, family).All(rules.FactsProtected);

    private static DescentCoupleView MaskDescentCouple(AudienceRules rules, DescentCoupleView couple, IReadOnlyList<Guid> people)
    {
        int protectedCount = people.Count(rules.FactsProtected);
        return protectedCount == 0 ? couple
            : protectedCount == people.Count ? couple with { Marks = [] }
            : couple with { Marks = [.. couple.Marks.Select(StripMark)] };
    }

    // A place page lists no fact with a protected own participant, since the fact's place would give theirs away.
    private static PlacePageView MaskPlacePage(AudienceRules rules, PlacePageView place) =>
        place with
        {
            Facts = [.. place.Facts
                .Where(f => Classify(rules, f.Participants) == FactShare.Whole)
                .Select(f => ShareFact(rules, f))
                .OfType<FactView>()],
        };

    // A citation list item leaves out the hidden people its names are linked to, and a masked citation's date.
    private static CitationListItem MaskListItem(AudienceRules rules, CitationListItem item) =>
        item with
        {
            PersonIds = VisibleIds(rules, item.PersonIds),
            Date = rules.CitationMasked(item.CitationId) ? null : item.Date,
        };

    // A citation link on a fact or relationship leaves out the hidden people its citation's names are linked to, and a masked citation's date.
    private static CitationLinkView MaskLink(AudienceRules rules, CitationLinkView link) =>
        link with
        {
            PersonIds = link.PersonIds is null ? null : VisibleIds(rules, link.PersonIds),
            RecordDate = rules.CitationMasked(link.CitationId) ? null : link.RecordDate,
        };

    // The people a citation's names are linked to, less the hidden ones.
    private static IReadOnlyList<Guid> VisibleIds(AudienceRules rules, IReadOnlyList<Guid> ids) => [.. ids.Where(id => !rules.IsHidden(id))];

    // The facts a citation cites follow the same rule as on a person's page; a cited fact of protected people only is left out.
    // A citation naming a person whose citations are protected keeps its source title and locator and loses its dates, text and
    // images, since the date of a record naming them is often the date of one of their own events.
    private static CitationView MaskCitation(AudienceRules rules, CitationView citation)
    {
        bool masked = rules.CitationMasked(citation.Id);
        return citation with
        {
            Date = masked ? null : citation.Date,
            RecordDate = masked ? null : citation.RecordDate,
            Untrusted = masked ? citation.Untrusted with { Notes = null, Transcription = null } : citation.Untrusted,
            Translations = masked ? [] : citation.Translations,
            Media = masked ? [] : citation.Media,
            Names = [.. citation.Names
                .Where(n => n.Person is null || !rules.IsHidden(n.Person.PersonId))
                .Select(n => MaskCitationName(rules, n, masked))],
            Cites = [.. citation.Cites.Select(c => MaskCited(rules, c, masked)).OfType<CitedView>()],
        };
    }

    private static CitationNameView MaskCitationName(AudienceRules rules, CitationNameView name, bool citationMasked)
    {
        if (name.Person is null)
        {
            return citationMasked ? name with { Untrusted = name.Untrusted with { Notes = null } } : name;
        }

        CitationNameView shown = name with { Person = MaskRelated(rules, name.Person) };
        return citationMasked
            ? shown with { Untrusted = new UntrustedCitationNameText(rules.MaskedCitationName(name.Person.PersonId) ?? name.Untrusted.NameAsWritten, null) }
            : shown;
    }

    private static CitedView? MaskCited(AudienceRules rules, CitedView cited, bool citationMasked)
    {
        // A cited relationship with a hidden or unlinked person on either side is dropped, as on a person's page.
        if (cited.Relationship is not null && cited.Persons.Any(p => rules.Unlinked(p.PersonId)))
        {
            return null;
        }

        // A cited association with an unlinked person on either end is dropped, as a relationship is.
        if (cited.Association is not null && cited.Persons.Any(p => rules.Unlinked(p.PersonId)))
        {
            return null;
        }

        CitedFactView? fact = cited.Fact;
        if (fact is not null)
        {
            FactShare share = Classify(rules, fact.Participants);
            if (share == FactShare.Dropped)
            {
                return null;
            }

            bool stripped = share == FactShare.Stripped;
            fact = fact with
            {
                Participants = MaskParticipants(rules, fact.Participants),
                Untrusted = stripped || citationMasked ? new UntrustedFactText(null, null) : fact.Untrusted,
                Date = stripped ? null : fact.Date,
                Place = stripped ? null : fact.Place,
            };
        }

        CitedRelationshipView? relationship = cited.Relationship;
        if (relationship is not null && citationMasked)
        {
            relationship = relationship with { Untrusted = new UntrustedRelationshipText(null) };
        }

        CitedAssociationView? association = cited.Association;
        if (association is not null && citationMasked)
        {
            association = association with { Untrusted = new UntrustedAssociationNotes(null) };
        }

        return cited with
        {
            Persons = [.. cited.Persons.Where(p => !rules.IsHidden(p.PersonId)).Select(p => MaskRelated(rules, p))],
            Fact = fact,
            Relationship = relationship,
            Association = association,
        };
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

        FactView masked = fact with
        {
            Participants = MaskParticipants(rules, fact.Participants),
            Citations = [.. fact.Citations.Select(c => MaskLink(rules, c))],
        };
        return share == FactShare.Stripped
            ? masked with { Date = null, Place = null, Untrusted = new UntrustedFactText(null, null) }
            : masked;
    }

    private static IReadOnlyList<FactParticipantView> MaskParticipants(AudienceRules rules, IReadOnlyList<FactParticipantView> participants) =>
        [.. participants.Where(p => !rules.IsHidden(p.PersonId)).Select(p => MaskParticipant(rules, p))];

    // A masked person's own page: the masked name and sex, and the rest as the audience's checkboxes allow, their own notes only with Notes.
    private static PersonView MaskOwnPage(AudienceRules rules, PersonView person, MaskedPersonName masked)
    {
        AudienceSettings settings = rules.Settings!;
        NameView? preferred = person.Names.FirstOrDefault();
        NameView name = new(
            preferred?.Id ?? Guid.Empty,
            preferred?.Order ?? 0,
            null,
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
            // Association records follow relationships: kept with Relationships, their notes only with Notes.
            Associations = [.. person.Associations
                .Where(a => a.Kind == Vocabulary.CitationRoleAssociation ? settings.CitationsInFull : settings.Relationships)
                .Select(a => settings.Notes || a.Kind == Vocabulary.CitationRoleAssociation ? a : a with { Untrusted = a.Untrusted with { Notes = null } })],
            Photo = settings.Photo ? person.Photo : null,
            Untrusted = settings.Notes ? person.Untrusted : new UntrustedPersonText(null),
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
