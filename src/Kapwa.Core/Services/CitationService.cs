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

        List<RecordPerson> recordPersons = await db.RecordPersons.AsNoTracking()
            .Where(r => r.CitationId == citationId)
            .OrderBy(r => r.Position)
            .ThenBy(r => r.Id)
            .ToListAsync(ct);
        Guid[] recordPersonIds = recordPersons.Select(r => r.Id).ToArray();
        List<IdentityLink> identityLinks = await db.IdentityLinks.AsNoTracking()
            .Where(l => recordPersonIds.Contains(l.RecordPersonId) && (l.Status == Vocabulary.Asserted || l.Status == Vocabulary.Rejected))
            .ToListAsync(ct);

        List<Claim> claims = await db.Claims.AsNoTracking()
            .Where(c => c.CitationId == citationId)
            .OrderBy(c => c.Position)
            .ThenBy(c => c.Id)
            .ToListAsync(ct);
        Guid[] claimIds = claims.Select(c => c.Id).ToArray();
        List<ClaimParticipant> claimParticipants = await db.ClaimParticipants.AsNoTracking()
            .Where(p => claimIds.Contains(p.ClaimId))
            .OrderBy(p => p.Position)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        List<SupportLink> supportLinks = await db.SupportLinks.AsNoTracking()
            .Where(s => claimIds.Contains(s.ClaimId))
            .OrderBy(s => s.Id)
            .ToListAsync(ct);

        Guid[] factIds = supportLinks.Where(s => s.TargetType == Vocabulary.Fact).Select(s => s.TargetId).ToArray();
        Guid[] relationshipIds = supportLinks.Where(s => s.TargetType == Vocabulary.Relationship).Select(s => s.TargetId).ToArray();
        Dictionary<Guid, Fact> facts = await db.Facts.AsNoTracking()
            .Where(f => factIds.Contains(f.Id))
            .ToDictionaryAsync(f => f.Id, ct);
        Dictionary<Guid, Relationship> relationships = await db.Relationships.AsNoTracking()
            .Where(r => relationshipIds.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, ct);
        List<FactParticipant> factParticipants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId))
            .OrderBy(p => p.Id)
            .ToListAsync(ct);

        Guid[] personIds = identityLinks.Select(l => l.PersonId)
            .Concat(factParticipants.Where(p => p.IsPrincipal).Select(p => p.PersonId))
            .Concat(relationships.Values.SelectMany(r => new[] { r.FromPersonId, r.ToPersonId }))
            .Distinct()
            .ToArray();
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Dictionary<Guid, IdentityLink> asserted = await BatchExecutor.AssertedLinksAsync(db, claimParticipants.Select(p => p.RecordPersonId).Distinct().ToArray(), ct);
        Dictionary<Guid, RecordPerson> recordPersonsById = recordPersons.ToDictionary(r => r.Id);

        ClaimSupportView SupportView(SupportLink link, Claim claim)
        {
            RelatedPersonView Person(Guid personId) => new(personId, new UntrustedName(firstNames.GetValueOrDefault(personId)));

            if (link.TargetType == Vocabulary.Fact && facts.TryGetValue(link.TargetId, out Fact? fact))
            {
                List<FactParticipant> holders = factParticipants.Where(p => p.FactId == fact.Id).ToList();
                bool needsReview = SupportConsistency.NeedsReview(claim, claimParticipants, asserted, fact, holders);
                return new ClaimSupportView(
                    link.Id, link.TargetType, link.TargetId, link.Stance, link.Note, false, needsReview, fact.Type,
                    holders.Where(h => h.IsPrincipal).Select(h => Person(h.PersonId)).ToList());
            }

            if (link.TargetType == Vocabulary.Relationship && relationships.TryGetValue(link.TargetId, out Relationship? relationship))
            {
                bool needsReview = SupportConsistency.NeedsReview(claim, claimParticipants, asserted, relationship);
                return new ClaimSupportView(
                    link.Id, link.TargetType, link.TargetId, link.Stance, link.Note, false, needsReview, relationship.Kind,
                    [Person(relationship.FromPersonId), Person(relationship.ToPersonId)]);
            }

            return new ClaimSupportView(link.Id, link.TargetType, link.TargetId, link.Stance, link.Note, true, false, null, []);
        }

        List<CitationRecordPersonView> recordPersonViews = recordPersons
            .Select(r => new CitationRecordPersonView(
                r.Id,
                r.Position,
                new UntrustedName(r.NameAsWritten),
                identityLinks
                    .Where(l => l.RecordPersonId == r.Id)
                    .OrderBy(l => l.Status == Vocabulary.Asserted ? 0 : 1)
                    .ThenBy(l => l.Id)
                    .Select(l => new RecordPersonLinkView(l.Id, l.PersonId, l.Status, l.Confidence, l.Reasoning, new UntrustedName(firstNames.GetValueOrDefault(l.PersonId))))
                    .ToList()))
            .ToList();

        List<CitationClaimView> claimViews = claims
            .Select(c => new CitationClaimView(
                c.Id,
                c.Position,
                c.Type,
                c.Quality,
                new UntrustedClaimText(c.Value, c.DateAsWritten, c.PlaceAsWritten, c.Informant, null),
                claimParticipants
                    .Where(p => p.ClaimId == c.Id)
                    .Select(p => new CitationClaimParticipantView(
                        p.RecordPersonId,
                        p.Role,
                        p.IsPrincipal,
                        new UntrustedParticipantText(p.RoleAsWritten, recordPersonsById.TryGetValue(p.RecordPersonId, out RecordPerson? r) ? r.NameAsWritten : null)))
                    .ToList(),
                supportLinks.Where(s => s.ClaimId == c.Id).Select(s => SupportView(s, c)).ToList(),
                ReadQueries.ViewDate(c)))
            .ToList();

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
        RelatedPersonView EntryPerson(Guid personId) => new(personId, new UntrustedName(entryPersonNames.GetValueOrDefault(personId)));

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
            new SourceSummaryView(source.Id, source.TemplateKey, source.DerivedFromSourceId, new UntrustedSourceText(source.Title, repositoryName, source.Fields, source.Notes)),
            citation.FolioSide,
            citation.AccessDate,
            citation.TemplateKey,
            citation.TemplateVersion,
            new UntrustedCitationText(citation.Book, citation.Folio, citation.EntryNumber, citation.Film, citation.ImageNumber, citation.Url, citation.Fields, citation.Notes),
            recordPersonViews,
            claimViews,
            media,
            externalIds,
            nameViews,
            cites));
    }
}