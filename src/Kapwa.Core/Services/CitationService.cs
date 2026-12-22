using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class CitationService(KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    public async Task<CitationView?> GetAsync(Actor actor, Guid citationId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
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

        List<CitationHoldingView> copies = (await ReadQueries.CopiesAsync(db, [citationId], ct))[citationId].ToList();
        List<MediaView> media = (await db.CitationImages.AsNoTracking()
            .Where(i => i.CitationId == citationId)
            .OrderBy(i => i.Id)
            .ToListAsync(ct))
            .Select(ReadQueries.MediaViewOf)
            .ToList();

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
        Guid[] citedAssociationIds = citationLinks.Where(l => l.AssociationId != null).Select(l => l.AssociationId!.Value).ToArray();
        Dictionary<Guid, Fact> citedFacts = await db.Facts.AsNoTracking()
            .Where(f => citedFactIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, Relationship> citedRelationships = await db.Relationships.AsNoTracking()
            .Where(r => citedRelationshipIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);
        Dictionary<Guid, Association> citedAssociations = await db.Associations.AsNoTracking()
            .Where(a => citedAssociationIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, ct);
        List<FactParticipant> citedParticipants = await db.FactParticipants.AsNoTracking()
            .Where(p => citedFactIds.Contains(p.FactId))
            .OrderBy(p => p.Id)
            .ToListAsync(ct);
        Guid[] citedPlaceIds = citedFacts.Values.Where(f => f.PlaceId != null).Select(f => f.PlaceId!.Value).Distinct().ToArray();
        Dictionary<Guid, Place> citedPlaces = await db.Places.AsNoTracking()
            .Where(p => citedPlaceIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        Dictionary<Guid, int> factCitedBy = await CitingCitationsAsync(
            ReadQueries.ShownCitationLinks(db).Where(l => l.FactId != null && citedFactIds.Contains(l.FactId.Value)), l => l.FactId!.Value, ct);
        Dictionary<Guid, int> relationshipCitedBy = await CitingCitationsAsync(
            ReadQueries.ShownCitationLinks(db).Where(l => l.RelationshipId != null && citedRelationshipIds.Contains(l.RelationshipId.Value)), l => l.RelationshipId!.Value, ct);
        Dictionary<Guid, int> associationCitedBy = await CitingCitationsAsync(
            ReadQueries.ShownCitationLinks(db).Where(l => l.AssociationId != null && citedAssociationIds.Contains(l.AssociationId.Value)), l => l.AssociationId!.Value, ct);
        Guid[] namedPersonIds = citationNames.Where(n => n.PersonId != null).Select(n => n.PersonId!.Value)
            .Concat(citedParticipants.Select(p => p.PersonId))
            .Concat(citedRelationships.Values.SelectMany(r => new[] { r.FromPersonId, r.ToPersonId }))
            .Concat(citedAssociations.Values.SelectMany(a => new[] { a.FromPersonId, a.ToPersonId }))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> namedPersonNames = await ReadQueries.FirstNamesAsync(db, namedPersonIds, ct);
        Dictionary<Guid, string> namedPersonSexes = await ReadQueries.SexesAsync(db, namedPersonIds, ct);
        RelatedPersonView NamedPerson(Guid personId) => new(personId, namedPersonSexes.GetValueOrDefault(personId), new UntrustedName(namedPersonNames.GetValueOrDefault(personId)));

        List<CitationNameView> nameViews = citationNames
            .Select(n => new CitationNameView(
                n.Id,
                n.Position,
                new UntrustedCitationNameText(n.NameAsWritten, n.Notes),
                n.PersonId is { } linkedId ? NamedPerson(linkedId) : null,
                n.Role))
            .ToList();

        CitedView CitedView(CitationLink link)
        {
            if (link.FactId is { } factId)
            {
                return citedFacts.TryGetValue(factId, out Fact? fact)
                    ? new CitedView(
                        link.Id,
                        link.Position,
                        Vocabulary.Fact,
                        factId,
                        fact.Type,
                        false,
                        citedParticipants.Where(p => p.FactId == factId).Select(p => NamedPerson(p.PersonId)).ToList(),
                        ReadQueries.ViewFact(fact, citedParticipants, namedPersonNames, namedPersonSexes, citedPlaces),
                        null,
                        factCitedBy.GetValueOrDefault(factId))
                    : new CitedView(link.Id, link.Position, Vocabulary.Fact, factId, null, true, []);
            }

            if (link.AssociationId is { } associationId)
            {
                Association? association = citedAssociations.GetValueOrDefault(associationId);
                return PairCited(
                    link,
                    Vocabulary.Association,
                    associationId,
                    association is null ? null : (association.Role, association.FromPersonId, association.ToPersonId),
                    associationCitedBy,
                    association: association is null ? null : new CitedAssociationView(association.Role, new UntrustedAssociationNotes(association.Notes)));
            }

            Guid relationshipId = link.RelationshipId!.Value;
            Relationship? relationship = citedRelationships.GetValueOrDefault(relationshipId);
            return PairCited(
                link,
                Vocabulary.Relationship,
                relationshipId,
                relationship is null ? null : (Vocabulary.ParentChild, relationship.FromPersonId, relationship.ToPersonId),
                relationshipCitedBy,
                relationship: relationship is null
                    ? null
                    : new CitedRelationshipView(relationship.RelationshipType, relationship.Status, new UntrustedRelationshipText(relationship.Notes)));
        }

        // A link to a relationship or an association, each of which joins two people; one no longer live reads as its kind and ID alone.
        CitedView PairCited(
            CitationLink link,
            string targetType,
            Guid targetId,
            (string Type, Guid From, Guid To)? pair,
            Dictionary<Guid, int> citedBy,
            CitedRelationshipView? relationship = null,
            CitedAssociationView? association = null) =>
            pair is { } live
                ? new CitedView(
                    link.Id,
                    link.Position,
                    targetType,
                    targetId,
                    live.Type,
                    false,
                    [NamedPerson(live.From), NamedPerson(live.To)],
                    null,
                    relationship,
                    citedBy.GetValueOrDefault(targetId),
                    association)
                : new CitedView(link.Id, link.Position, targetType, targetId, null, true, []);

        List<CitedView> cites = citationLinks.Where(l => l.FactId != null).Select(CitedView)
            .Concat(citationLinks.Where(l => l.FactId == null).Select(CitedView))
            .ToList();

        List<CitationTranslationView> translations = (await db.CitationTranslations.AsNoTracking()
            .Where(t => t.CitationId == citationId)
            .ToListAsync(ct))
            .OrderBy(t => t.Language, StringComparer.Ordinal)
            .Select(t => new CitationTranslationView(
                t.Id,
                t.Language,
                Languages.NameOf(t.Language),
                t.TranscriptionRevision != citation.TranscriptionRevision,
                new UntrustedCitationTranslationText(t.Text)))
            .ToList();

        return projection.Project(rules, new CitationView(
            citation.Id,
            citation.Version,
            new SourceSummaryView(source.Id, ReadQueries.ViewDate(source), new UntrustedSourceText(source.Title, source.Notes), await ReadQueries.HoldingsOfAsync(db, source.Id, ct), source.IsPrivate),
            ReadQueries.ViewDate(citation),
            ReadQueries.RecordDate(citation, source),
            new UntrustedCitationText(citation.Locator, citation.Notes, citation.Transcription),
            copies,
            media,
            nameViews,
            cites,
            translations,
            citation.IsPrivate));
    }

    // How many citations the reader may see hold a live citation of each fact or relationship the links cite; a citation that cites one
    // twice counts once.
    private static Task<Dictionary<Guid, int>> CitingCitationsAsync(
        IQueryable<CitationLink> links, System.Linq.Expressions.Expression<Func<CitationLink, Guid>> target, CancellationToken ct) =>
        links
            .GroupBy(target)
            .Select(g => new { g.Key, Count = g.Select(l => l.CitationId).Distinct().Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
}