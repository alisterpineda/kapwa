using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonService(KapwaDbContext db, IReadProjection projection)
{
    public async Task<PersonView?> GetAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        Person? person = await db.Persons.AsNoTracking().FirstOrDefaultAsync(p => p.Id == personId, ct);
        if (person is null)
        {
            return null;
        }

        List<PersonName> nameRows = await db.PersonNames.AsNoTracking()
            .Where(n => n.PersonId == personId)
            .OrderBy(n => n.Order)
            .ToListAsync(ct);
        Guid[] nameIds = nameRows.Select(n => n.Id).ToArray();
        List<NamePart> nameParts = await db.NameParts.AsNoTracking()
            .Where(p => nameIds.Contains(p.PersonNameId))
            .OrderBy(p => p.Position)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        List<NameView> names = nameRows
            .Select(n => new NameView(
                n.Id,
                n.Order,
                new UntrustedName(n.NameAsWritten),
                n.SortKey,
                nameParts.Where(p => p.PersonNameId == n.Id).Select(p => new NamePartView(p.Type, new UntrustedPartText(p.Value))).ToList()))
            .ToList();

        List<Fact> facts = await db.Facts.AsNoTracking()
            .Where(f => db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == personId))
            .OrderBy(f => f.Type)
            .ThenBy(f => f.Order)
            .ThenBy(f => f.Id)
            .ToListAsync(ct);
        Guid[] factIds = facts.Select(f => f.Id).ToArray();
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId))
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        Guid[] participantIds = participants.Select(p => p.PersonId).Distinct().ToArray();
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, participantIds, ct);
        Dictionary<Guid, string> participantSexes = await ReadQueries.SexesAsync(db, participantIds, ct);

        List<Relationship> relationships = await db.Relationships.AsNoTracking()
            .Where(r => r.FromPersonId == personId || r.ToPersonId == personId)
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);
        Guid[] childIds = relationships.Where(r => r.FromPersonId == personId).Select(r => r.ToPersonId).Distinct().ToArray();
        List<Relationship> siblingParents = await ReadQueries.ParentRelationships(db, childIds)
            .Where(r => r.FromPersonId != personId)
            .ToListAsync(ct);
        Guid[] parentIds = relationships.Where(r => r.ToPersonId == personId && r.Status != Vocabulary.Disproven).Select(r => r.FromPersonId).Distinct().ToArray();
        List<Relationship> siblingTies = await ReadQueries.ChildRelationships(db, parentIds)
            .Where(r => r.ToPersonId != personId)
            .ToListAsync(ct);
        Guid[] spouseIds = facts
            .Where(f => f.Type == Vocabulary.Marriage)
            .SelectMany(f => participants.Where(p => p.FactId == f.Id && p.PersonId != personId).Select(p => p.PersonId))
            .Distinct()
            .ToArray();
        Guid[] otherIds = relationships.Select(r => r.FromPersonId == personId ? r.ToPersonId : r.FromPersonId)
            .Concat(siblingParents.Select(r => r.FromPersonId))
            .Concat(siblingTies.Select(r => r.ToPersonId))
            .Concat(spouseIds)
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> otherNames = await ReadQueries.FirstNamesAsync(db, otherIds, ct);
        Dictionary<Guid, string> otherSexes = await ReadQueries.SexesAsync(db, otherIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(
            db, participantIds.Concat(otherIds).Distinct().ToArray(), ct);

        LifeDatesView? LifeOf(Guid id) => lives.TryGetValue(id, out (Fact? Birth, Fact? Death) found) ? ReadQueries.ViewLife(found.Birth, found.Death) : null;

        Guid[] relationshipIds = relationships.Select(r => r.Id).ToArray();
        List<CitationLink> citationLinks = await db.CitationLinks.AsNoTracking()
            .Where(l => (l.FactId != null && factIds.Contains(l.FactId.Value)) || (l.RelationshipId != null && relationshipIds.Contains(l.RelationshipId.Value)))
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> cited = await ReadQueries.CitationsWithSourcesAsync(
            db, citationLinks.Select(l => l.CitationId).Distinct().ToArray(), ct);
        List<CitationName> citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId == personId)
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> naming = await ReadQueries.CitationsWithSourcesAsync(
            db, citationNames.Select(n => n.CitationId).Distinct().ToArray(), ct);
        Dictionary<Guid, string> recordEvents = await ReadQueries.RecordEventsAsync(
            db, citationLinks.Select(l => l.CitationId).Concat(citationNames.Select(n => n.CitationId)).Distinct().ToArray(), ct);

        List<CitationLinkView> CitationsOf(Guid targetId) => citationLinks
            .Where(l => (l.FactId == targetId || l.RelationshipId == targetId) && cited.ContainsKey(l.CitationId))
            .OrderBy(l => l.CitationId)
            .ThenBy(l => l.Position)
            .ThenBy(l => l.Id)
            .Select(l =>
            {
                (Citation citation, Source source) = cited[l.CitationId];
                return new CitationLinkView(l.Id, citation.Id, source.Id, new UntrustedCitationLinkText(l.Quote, l.Note, source.Title), ReadQueries.RecordDate(citation, source), ReadQueries.ViewLocator(citation), recordEvents.GetValueOrDefault(citation.Id));
            })
            .ToList();

        bool IsUnsourced(Guid targetId) => CitationsOf(targetId).Count == 0;

        Guid[] placeIds = facts.Where(f => f.PlaceId is not null).Select(f => f.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, Place> places = await db.Places.AsNoTracking()
            .Where(p => placeIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        List<FactView> factViews = facts
            .Select(f =>
            {
                CitedFactView said = ReadQueries.ViewFact(f, participants, firstNames, participantSexes, places);
                return new FactView(
                    f.Id, f.Type, Vocabulary.FactKindOf(f.Type), said.Untrusted, said.Participants.Select(p => p with { Life = LifeOf(p.PersonId) }).ToList(), said.Date, said.Place, f.Order, IsUnsourced(f.Id), CitationsOf(f.Id));
            })
            .ToList();

        RelatedPersonView RelatedPerson(Guid id) => new(id, otherSexes.GetValueOrDefault(id), new UntrustedName(otherNames.GetValueOrDefault(id)), LifeOf(id));

        List<RelationshipView> relationshipViews = relationships
            .Select(r =>
            {
                bool isParent = r.FromPersonId == personId;
                Guid otherId = isParent ? r.ToPersonId : r.FromPersonId;
                return new RelationshipView(
                    r.Id,
                    r.RelationshipType,
                    r.Status,
                    isParent ? Vocabulary.Parent : Vocabulary.Child,
                    RelatedPerson(otherId),
                    isParent
                        ? siblingParents.Where(s => s.ToPersonId == r.ToPersonId).Select(s => s.FromPersonId).Distinct().Select(RelatedPerson).ToList()
                        : [],
                    r.Order,
                    IsUnsourced(r.Id),
                    CitationsOf(r.Id),
                    new UntrustedRelationshipText(r.Notes));
            })
            .ToList();

        List<SiblingView> siblings = siblingTies
            .GroupBy(r => r.ToPersonId)
            .Select(g => new SiblingView(
                RelatedPerson(g.Key),
                g.Select(r => new SiblingTieView(RelatedPerson(r.FromPersonId), r.RelationshipType, r.Status)).ToList()))
            .OrderBy(s => s.Person.Life?.Birth is null ? 1 : 0)
            .ThenBy(s => s.Person.Life?.Birth?.SortDate)
            .ThenBy(s => s.Person.Untrusted.NameAsWritten, StringComparer.Ordinal)
            .ThenBy(s => s.Person.PersonId)
            .ToList();

        // Each relative once, by the first relation that fits: child, then parent, then spouse.
        List<(Guid Id, string Relation)> relatives = [];
        foreach (Guid id in relationships.Where(r => r.FromPersonId == personId && r.Status != Vocabulary.Disproven).Select(r => r.ToPersonId))
        {
            relatives.Add((id, Vocabulary.Child));
        }

        foreach (Guid id in parentIds)
        {
            relatives.Add((id, Vocabulary.Parent));
        }

        foreach (Guid id in spouseIds)
        {
            relatives.Add((id, Vocabulary.Spouse));
        }

        List<FamilyEventView> familyEvents = relatives
            .GroupBy(r => r.Id)
            .Select(g => g.First())
            .Where(r => r.Id != personId)
            .Select(r =>
            {
                if (!lives.TryGetValue(r.Id, out (Fact? Birth, Fact? Death) found))
                {
                    return null;
                }

                Fact? fact = r.Relation == Vocabulary.Child ? found.Birth : found.Death;
                return fact is not null && ReadQueries.ViewDate(fact) is { } date
                    ? new FamilyEventView(fact.Id, fact.Type, r.Relation, RelatedPerson(r.Id), date)
                    : null;
            })
            .OfType<FamilyEventView>()
            .OrderBy(e => e.Date.SortDate)
            .ThenBy(e => e.FactId)
            .ToList();

        List<ExternalIdView> externalIds = await db.ExternalIds.AsNoTracking()
            .Where(e => e.RecordType == BatchExecutor.PersonRecordType && e.RecordId == personId)
            .OrderBy(e => e.Id)
            .Select(e => new ExternalIdView(e.System, new UntrustedExternalId(e.Value)))
            .ToListAsync(ct);

        List<NamedInCitationView> namedIn = citationNames
            .Where(n => naming.ContainsKey(n.CitationId))
            .Select(n => (Name: n, naming[n.CitationId].Citation, naming[n.CitationId].Source))
            .OrderBy(x => x.Source.Title, StringComparer.Ordinal)
            .ThenBy(x => x.Citation.Id)
            .ThenBy(x => x.Name.Position)
            .ThenBy(x => x.Name.Id)
            .Select(x => new NamedInCitationView(x.Name.Id, x.Citation.Id, x.Source.Id, new UntrustedCitationName(x.Name.NameAsWritten, x.Name.Description, x.Source.Title), ReadQueries.RecordDate(x.Citation, x.Source), ReadQueries.ViewLocator(x.Citation), recordEvents.GetValueOrDefault(x.Citation.Id)))
            .ToList();

        return projection.Project(actor, new PersonView(person.Id, person.Sex, person.LivingStatus, person.Version, names, factViews, relationshipViews, externalIds, namedIn, siblings, familyEvents));
    }
}