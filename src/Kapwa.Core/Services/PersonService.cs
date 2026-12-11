using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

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

        List<Fact> facts = await ReadQueries.FactsOf(db, [personId])
            .OrderBy(f => f.Type)
            .ThenBy(f => f.Order)
            .ThenBy(f => f.Id)
            .ToListAsync(ct);
        IReadOnlyList<FactView> factViews = await ReadQueries.FactViewsAsync(db, facts, ct);

        List<Relationship> relationships = await ReadQueries.RelationshipsOf(db, [personId])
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
        Guid[] spouseIds = factViews
            .Where(f => f.Type == Vocabulary.Marriage)
            .SelectMany(f => f.Participants.Where(p => p.PersonId != personId).Select(p => p.PersonId))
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
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, otherIds, ct);

        LifeDatesView? LifeOf(Guid id) => lives.TryGetValue(id, out (Fact? Birth, Fact? Death) found) ? ReadQueries.ViewLife(found.Birth, found.Death) : null;

        Guid[] relationshipIds = relationships.Select(r => r.Id).ToArray();
        List<CitationLink> citationLinks = await db.CitationLinks.AsNoTracking()
            .Where(l => l.RelationshipId != null && relationshipIds.Contains(l.RelationshipId.Value))
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> cited = await ReadQueries.CitationsWithSourcesAsync(
            db, citationLinks.Select(l => l.CitationId).Distinct().ToArray(), ct);
        List<CitationName> citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.PersonId == personId)
            .ToListAsync(ct);
        Dictionary<Guid, (Citation Citation, Source Source)> naming = await ReadQueries.CitationsWithSourcesAsync(
            db, citationNames.Select(n => n.CitationId).Distinct().ToArray(), ct);
        Guid[] citationIds = citationLinks.Select(l => l.CitationId).Concat(citationNames.Select(n => n.CitationId)).Distinct().ToArray();
        Dictionary<Guid, string> recordEvents = await ReadQueries.RecordEventsAsync(db, citationIds, ct);
        ILookup<Guid, CitationHoldingView> copies = await ReadQueries.CopiesAsync(db, citationIds, ct);
        CitedNames named = await ReadQueries.CitedNamesAsync(db, citationIds, ct);

        List<CitationLinkView> CitationsOf(Guid relationshipId) =>
            ReadQueries.ViewCitationLinks(citationLinks.Where(l => l.RelationshipId == relationshipId), cited, recordEvents, copies, named);

        RelatedPersonView RelatedPerson(Guid id) => new(id, otherSexes.GetValueOrDefault(id), new UntrustedName(otherNames.GetValueOrDefault(id)), LifeOf(id));

        List<RelationshipView> relationshipViews = relationships
            .Select(r =>
            {
                bool isParent = r.FromPersonId == personId;
                Guid otherId = isParent ? r.ToPersonId : r.FromPersonId;
                List<CitationLinkView> citations = CitationsOf(r.Id);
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
                    citations.Count == 0,
                    citations,
                    new UntrustedRelationshipText(r.Notes));
            })
            .ToList();

        List<SiblingView> siblings = siblingTies
            .GroupBy(r => r.ToPersonId)
            .Select(g => new SiblingView(
                RelatedPerson(g.Key),
                g.Select(r => new SiblingTieView(RelatedPerson(r.FromPersonId), r.RelationshipType, r.Status)).ToList()))
            .ToList();
        siblings = [.. ReadQueries.OrderByBirth(siblings, s => s.Person.Life, s => s.Person.Untrusted.NameAsWritten, s => s.Person.PersonId)];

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
            .Where(e => e.RecordType == RecordTypes.Person && e.RecordId == personId)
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
            .Select(x => new NamedInCitationView(x.Name.Id, x.Citation.Id, x.Source.Id, new UntrustedCitationName(x.Name.NameAsWritten, x.Name.Notes, x.Source.Title), ReadQueries.RecordDate(x.Citation, x.Source), ReadQueries.ViewLocator(x.Citation, copies), recordEvents.GetValueOrDefault(x.Citation.Id)))
            .ToList();

        Guid? portraitMediaId = person.PortraitMediaId is { } portraitId && await db.Media.AnyAsync(m => m.Id == portraitId, ct)
            ? portraitId
            : null;

        return projection.Project(actor, new PersonView(person.Id, person.Sex, person.LivingStatus, person.Version, names, factViews, relationshipViews, externalIds, namedIn, siblings, familyEvents, portraitMediaId));
    }

    // The images a person's photo can be chosen from: live images on live copies of live citations with a live name linked to the person,
    // in the order the citations were made, then the images. Null for an unknown person.
    public async Task<IReadOnlyList<MediaView>?> ImagesAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            return null;
        }

        var rows = await (
                from m in ReadQueries.PortraitChoices(db, personId).AsNoTracking()
                join h in db.CitationHoldings on m.CitationHoldingId equals h.Id
                join c in db.Citations on h.CitationId equals c.Id
                orderby c.CreatedAt, m.CreatedAt, m.Id
                select new { Media = m, CitationId = c.Id })
            .ToListAsync(ct);
        List<MediaView> images = rows.Select(x => ReadQueries.MediaViewOf(x.Media, x.CitationId)).ToList();
        return projection.Project(actor, images);
    }
}