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
            externalIds));
    }
}