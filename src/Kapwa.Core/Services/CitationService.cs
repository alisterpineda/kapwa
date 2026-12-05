using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class CitationService(KapwaDbContext db, IReadProjection projection)
{
    public async Task<CitationView?> GetAsync(Actor actor, Guid citationId, CancellationToken ct)
    {
        Citation? citation = await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == citationId, ct);
        if (citation is null)
        {
            return null;
        }

        Source? source = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == citation.SourceId, ct);
        if (source is null)
        {
            return null;
        }

        List<MediaView> media = (await db.Media.AsNoTracking()
            .Where(m => m.CitationId == citationId)
            .OrderBy(m => m.Id)
            .ToListAsync(ct))
            .Select(m => new MediaView(m.Id, m.CitationId, m.ContentType, m.ByteSize, m.Sha256, new UntrustedCaption(m.Caption)))
            .ToList();
        List<ExternalIdView> externalIds = await db.ExternalIds.AsNoTracking()
            .Where(e => e.RecordType == BatchExecutor.CitationRecordType && e.RecordId == citationId)
            .OrderBy(e => e.Id)
            .Select(e => new ExternalIdView(e.System, new UntrustedExternalId(e.Value)))
            .ToListAsync(ct);

        List<CitationName> citationNames = await db.CitationNames.AsNoTracking()
            .Where(n => n.CitationId == citationId)
            .OrderBy(n => n.Position)
            .ThenBy(n => n.Id)
            .ToListAsync(ct);
        List<CitationLink> citationLinks = await db.CitationLinks.AsNoTracking()
            .Where(l => l.CitationId == citationId)
            .OrderBy(l => l.Position)
            .ThenBy(l => l.Id)
            .ToListAsync(ct);
        Guid[] citedFactIds = citationLinks.Where(l => l.FactId != null).Select(l => l.FactId!.Value).ToArray();
        Guid[] citedRelationshipIds = citationLinks.Where(l => l.RelationshipId != null).Select(l => l.RelationshipId!.Value).ToArray();
        Dictionary<Guid, Fact> citedFacts = await db.Facts.AsNoTracking()
            .Where(f => citedFactIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, Relationship> citedRelationships = await db.Relationships.AsNoTracking()
            .Where(r => citedRelationshipIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);
        List<FactParticipant> citedParticipants = await db.FactParticipants.AsNoTracking()
            .Where(p => citedFactIds.Contains(p.FactId))
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        Guid[] citedPlaceIds = citedFacts.Values.Where(f => f.PlaceId != null).Select(f => f.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, Place> citedPlaces = await db.Places.AsNoTracking()
            .Where(p => citedPlaceIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        Dictionary<Guid, int> factCitedBy = await CitingCitationsAsync(
            db.CitationLinks.Where(l => l.FactId != null && citedFactIds.Contains(l.FactId.Value)), l => l.FactId!.Value, ct);
        Dictionary<Guid, int> relationshipCitedBy = await CitingCitationsAsync(
            db.CitationLinks.Where(l => l.RelationshipId != null && citedRelationshipIds.Contains(l.RelationshipId.Value)), l => l.RelationshipId!.Value, ct);
        Guid[] namedPersonIds = citationNames.Where(n => n.PersonId != null).Select(n => n.PersonId!.Value)
            .Concat(citedParticipants.Select(p => p.PersonId))
            .Concat(citedRelationships.Values.SelectMany(r => new[] { r.FromPersonId, r.ToPersonId }))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> namedPersonNames = await ReadQueries.FirstNamesAsync(db, namedPersonIds, ct);
        Dictionary<Guid, string> namedPersonSexes = await ReadQueries.SexesAsync(db, namedPersonIds, ct);
        RelatedPersonView NamedPerson(Guid personId) => new(personId, namedPersonSexes.GetValueOrDefault(personId), new UntrustedName(namedPersonNames.GetValueOrDefault(personId)));

        List<CitationNameView> nameViews = citationNames
            .Select(n => new CitationNameView(
                n.Id,
                n.Position,
                new UntrustedCitationNameText(n.NameAsWritten, n.Description),
                n.PersonId is { } linkedId ? NamedPerson(linkedId) : null))
            .ToList();

        CitedConclusionView CitedView(CitationLink link)
        {
            UntrustedCitationLinkText text = new(link.Quote, link.Note, null);
            if (link.FactId is { } factId)
            {
                return citedFacts.TryGetValue(factId, out Fact? fact)
                    ? new CitedConclusionView(
                        link.Id,
                        link.Position,
                        Vocabulary.Fact,
                        factId,
                        fact.Type,
                        false,
                        citedParticipants.Where(p => p.FactId == factId).Select(p => NamedPerson(p.PersonId)).ToList(),
                        text,
                        ReadQueries.ViewFact(fact, citedParticipants, namedPersonNames, namedPersonSexes, citedPlaces),
                        null,
                        factCitedBy.GetValueOrDefault(factId))
                    : new CitedConclusionView(link.Id, link.Position, Vocabulary.Fact, factId, null, true, [], text);
            }

            Guid relationshipId = link.RelationshipId!.Value;
            return citedRelationships.TryGetValue(relationshipId, out Relationship? relationship)
                ? new CitedConclusionView(link.Id, link.Position, Vocabulary.Relationship, relationshipId, Vocabulary.ParentChild, false, [NamedPerson(relationship.FromPersonId), NamedPerson(relationship.ToPersonId)], text, null, new CitedRelationshipView(relationship.RelationshipType, relationship.Status, new UntrustedRelationshipText(relationship.Notes)), relationshipCitedBy.GetValueOrDefault(relationshipId))
                : new CitedConclusionView(link.Id, link.Position, Vocabulary.Relationship, relationshipId, null, true, [], text);
        }

        List<CitedConclusionView> cites = citationLinks.Where(l => l.FactId != null).Select(CitedView)
            .Concat(citationLinks.Where(l => l.FactId == null).Select(CitedView))
            .ToList();

        return projection.Project(actor, new CitationView(
            citation.Id,
            citation.Version,
            new SourceSummaryView(source.Id, ReadQueries.ViewDate(source), new UntrustedSourceText(source.Title, source.Notes, source.DateAsWritten), await ReadQueries.HoldingsOfAsync(db, source.Id, ct)),
            citation.FolioSide,
            citation.AccessDate,
            ReadQueries.ViewDate(citation),
            ReadQueries.RecordDate(citation, source),
            new UntrustedCitationText(citation.Book, citation.Folio, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.Notes, citation.DateAsWritten),
            media,
            externalIds,
            nameViews,
            cites));
    }

    // How many citations hold a live citation of each fact or relationship the links cite; a citation that cites one twice counts once.
    private static Task<Dictionary<Guid, int>> CitingCitationsAsync(
        IQueryable<CitationLink> links, System.Linq.Expressions.Expression<Func<CitationLink, Guid>> target, CancellationToken ct) =>
        links.AsNoTracking()
            .GroupBy(target)
            .Select(g => new { g.Key, Count = g.Select(l => l.CitationId).Distinct().Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
}