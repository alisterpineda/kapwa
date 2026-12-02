using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class CitationService(KapwaDbContext db, TreeService trees, IReadProjection projection)
{
    public async Task<CitationView?> GetAsync(Actor actor, Guid treeId, Guid citationId, CancellationToken ct)
    {
        if (await trees.GetAsync(actor, treeId, ct) is null)
        {
            return null;
        }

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

        string? repositoryName = source.RepositoryId is { } repositoryId
            ? await db.Repositories.AsNoTracking().Where(r => r.Id == repositoryId).Select(r => r.Name).FirstOrDefaultAsync(ct)
            : null;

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

        List<EntryName> entryNames = await db.EntryNames.AsNoTracking()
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
        Guid[] namedPersonIds = entryNames.Where(n => n.PersonId != null).Select(n => n.PersonId!.Value)
            .Concat(citedParticipants.Select(p => p.PersonId))
            .Concat(citedRelationships.Values.SelectMany(r => new[] { r.FromPersonId, r.ToPersonId }))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> entryPersonNames = await ReadQueries.FirstNamesAsync(db, namedPersonIds, ct);
        Dictionary<Guid, string> entryPersonSexes = await ReadQueries.SexesAsync(db, namedPersonIds, ct);
        RelatedPersonView EntryPerson(Guid personId) => new(personId, entryPersonSexes.GetValueOrDefault(personId), new UntrustedName(entryPersonNames.GetValueOrDefault(personId)));

        List<EntryNameView> nameViews = entryNames
            .Select(n => new EntryNameView(
                n.Id,
                n.Position,
                new UntrustedEntryNameText(n.NameAsWritten, n.Description),
                n.PersonId is { } linkedId ? EntryPerson(linkedId) : null))
            .ToList();

        CitedConclusionView CitedView(CitationLink link)
        {
            UntrustedCitationLinkText text = new(link.Quote, link.Note, null);
            if (link.FactId is { } factId)
            {
                return citedFacts.TryGetValue(factId, out Fact? fact)
                    ? new CitedConclusionView(link.Id, link.Position, Vocabulary.Fact, factId, fact.Type, false, citedParticipants.Where(p => p.FactId == factId).Select(p => EntryPerson(p.PersonId)).ToList(), text)
                    : new CitedConclusionView(link.Id, link.Position, Vocabulary.Fact, factId, null, true, [], text);
            }

            Guid relationshipId = link.RelationshipId!.Value;
            return citedRelationships.TryGetValue(relationshipId, out Relationship? relationship)
                ? new CitedConclusionView(link.Id, link.Position, Vocabulary.Relationship, relationshipId, relationship.Kind, false, [EntryPerson(relationship.FromPersonId), EntryPerson(relationship.ToPersonId)], text)
                : new CitedConclusionView(link.Id, link.Position, Vocabulary.Relationship, relationshipId, null, true, [], text);
        }

        List<CitedConclusionView> cites = citationLinks.Where(l => l.FactId != null).Select(CitedView)
            .Concat(citationLinks.Where(l => l.FactId == null).Select(CitedView))
            .ToList();

        return projection.Project(actor, new CitationView(
            citation.Id,
            citation.Version,
            new SourceSummaryView(source.Id, source.DerivedFromSourceId, new UntrustedSourceText(source.Title, repositoryName, source.Notes)),
            citation.FolioSide,
            citation.AccessDate,
            new UntrustedCitationText(citation.Book, citation.Folio, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.Notes),
            media,
            externalIds,
            nameViews,
            cites));
    }
}