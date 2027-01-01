namespace Kapwa.Core.Reads;

// Several people read in one call, in the order asked, and the IDs that are no person the audience may see. A person here is what
// PersonView holds, but each citation the people rest on or are named in is described once, in Citations, in the order first met, and
// their facts, relationships, associations and names point at it by ID, since one record is cited by most of what it states.
public sealed record PeopleView(IReadOnlyList<ReadPersonView> People, IReadOnlyList<ReadCitationView> Citations, IReadOnlyList<Guid> NotFound)
{
    // Takes people as the audience may read them, so a citation says only what one of them already says.
    public static PeopleView Of(IReadOnlyList<PersonView> people, IReadOnlyList<Guid> notFound)
    {
        List<ReadCitationView> citations = [];
        Dictionary<Guid, int> listed = [];

        // A name's citation comes without the names and people a link's has, so a link fills them in when it comes later.
        void List(ReadCitationView citation)
        {
            if (listed.TryAdd(citation.CitationId, citations.Count))
            {
                citations.Add(citation);
            }
            else if (citations[listed[citation.CitationId]].PersonIds is null)
            {
                citations[listed[citation.CitationId]] = citation;
            }
        }

        IReadOnlyList<CitationPointerView> Point(IReadOnlyList<CitationLinkView> links)
        {
            foreach (CitationLinkView link in links)
            {
                List(new ReadCitationView(link.CitationId, link.SourceId, link.Untrusted, link.RecordDate, link.Locator, link.RecordEvent, link.PersonIds));
            }

            return [.. links.Select(l => new CitationPointerView(l.CitationLinkId, l.CitationId))];
        }

        ReadNamedInView PointName(NamedInCitationView name)
        {
            List(new ReadCitationView(name.CitationId, name.SourceId, new UntrustedCitationLinkText(name.Untrusted.SourceTitle ?? ""), name.RecordDate, name.Locator, name.RecordEvent, null));
            return new ReadNamedInView(name.CitationNameId, name.CitationId, new UntrustedReadName(name.Untrusted.NameAsWritten, name.Untrusted.Notes), name.Role);
        }

        List<ReadPersonView> read = [.. people.Select(p => new ReadPersonView(
            p.Id,
            p.Sex,
            p.Version,
            p.Names,
            [.. p.Facts.Select(f => new ReadFactView(f.Id, f.Type, f.Kind, f.Untrusted, f.Participants, f.Date, f.Place, f.Order, f.Unsourced, Point(f.Citations)))],
            [.. p.Relationships.Select(r => new ReadRelationshipView(r.Id, r.RelationshipType, r.Status, r.Role, r.OtherPerson, r.CoParents, r.Order, r.Unsourced, Point(r.Citations), r.Untrusted))],
            p.ExternalIds,
            [.. p.NamedIn.Select(PointName)],
            p.Siblings,
            p.FamilyEvents,
            p.Couples,
            [.. p.Associations.Select(a => new ReadAssociationView(a.Kind, a.Role, a.Side, a.CitationId, a.CitationNameId, a.AssociationId, a.EventType, a.About, a.Names, a.OtherPerson, Point(a.Citations), a.Date, a.Untrusted))],
            p.PossibleMatches,
            p.Photo,
            p.Untrusted,
            p.LifeStatus))];
        return new PeopleView(read, citations, notFound);
    }
}

// A citation the people of one read rest on or are named in. PersonIds and Untrusted.Names are as on CitationLinkView, and left out for a
// citation that only names one of the people.
public sealed record ReadCitationView(Guid CitationId, Guid SourceId, UntrustedCitationLinkText Untrusted, DateView? RecordDate, CitationLocatorView? Locator, string? RecordEvent, IReadOnlyList<Guid>? PersonIds);

public sealed record CitationPointerView(Guid CitationLinkId, Guid CitationId);

public sealed record ReadPersonView(Guid Id, string Sex, int Version, IReadOnlyList<NameView> Names, IReadOnlyList<ReadFactView> Facts, IReadOnlyList<ReadRelationshipView> Relationships, IReadOnlyList<ExternalIdView> ExternalIds, IReadOnlyList<ReadNamedInView> NamedIn, IReadOnlyList<SiblingView> Siblings, IReadOnlyList<FamilyEventView> FamilyEvents, IReadOnlyList<CoupleView> Couples, IReadOnlyList<ReadAssociationView> Associations, IReadOnlyList<PossibleMatchView> PossibleMatches, PersonPhotoView? Photo, UntrustedPersonText Untrusted, LifeStatusView? LifeStatus);

public sealed record ReadFactView(Guid Id, string Type, string Kind, UntrustedFactText Untrusted, IReadOnlyList<FactParticipantView> Participants, DateView? Date, PlaceView? Place, int Order, bool Unsourced, IReadOnlyList<CitationPointerView> Citations);

public sealed record ReadRelationshipView(Guid Id, string RelationshipType, string? Status, string Role, RelatedPersonView OtherPerson, IReadOnlyList<RelatedPersonView> CoParents, int Order, bool Unsourced, IReadOnlyList<CitationPointerView> Citations, UntrustedRelationshipText Untrusted);

public sealed record ReadAssociationView(string Kind, string Role, string Side, Guid? CitationId, Guid? CitationNameId, Guid? AssociationId, string? EventType, IReadOnlyList<RelatedPersonView> About, IReadOnlyList<AssociationNameView> Names, RelatedPersonView? OtherPerson, IReadOnlyList<CitationPointerView> Citations, DateView? Date, UntrustedAssociationText Untrusted);

public sealed record ReadNamedInView(Guid CitationNameId, Guid CitationId, UntrustedReadName Untrusted, string? Role);

public sealed record UntrustedReadName(string? NameAsWritten, string? Notes);
