using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class EvidenceService(BatchExecutor executor, KapwaDbContext db, TreeService trees)
{
    private const string SourceRef = "source";
    private const string CitationRef = "citation";
    private const string RepositoryRef = "repository";

    public async Task<SourceBundleResult> AddSourceBundleAsync(Actor actor, Guid treeId, SourceBundle bundle, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        await trees.RequireAsync(actor, treeId, ct);

        if ((bundle.SourceId is null) == (bundle.Source is null))
        {
            throw new BatchRejectedException("invalid_bundle", "Give exactly one of sourceId and source.");
        }

        if (bundle.Citation is null || bundle.RecordPersons is null || bundle.Claims is null
            || bundle.RecordPersons.Contains(null!) || bundle.Claims.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle needs a citation, a list of record-persons and a list of claims, none of them null.");
        }

        foreach (NewRecordPerson recordPerson in bundle.RecordPersons)
        {
            if (string.IsNullOrWhiteSpace(recordPerson.Ref))
            {
                throw new BatchRejectedException("invalid_text", "A record-person ref must not be blank.");
            }
        }

        for (int index = 0; index < bundle.Claims.Count; index++)
        {
            CheckParticipants(bundle.Claims[index], index);
        }

        List<BatchOperation> operations = [];
        RecordRef sourceReference;
        if (bundle.Source is { } source)
        {
            RecordRef? repository = null;
            if (source.RepositoryName is { } repositoryName)
            {
                BatchExecutor.CheckText(repositoryName, TextLimits.Short);
                Guid? existingId = await db.Repositories.AsNoTracking()
                    .Where(r => r.Name == repositoryName)
                    .OrderBy(r => r.Id)
                    .Select(r => (Guid?)r.Id)
                    .FirstOrDefaultAsync(ct);
                if (existingId is { } found)
                {
                    repository = new RecordRef(found, null);
                }
                else
                {
                    operations.Add(new CreateRepositoryOperation(RepositoryRef, repositoryName));
                    repository = new RecordRef(null, RepositoryRef);
                }
            }

            RecordRef? derivedFrom = source.DerivedFromSourceId is { } derivedFromId ? new RecordRef(derivedFromId, null) : null;
            operations.Add(new CreateSourceOperation(SourceRef, source.Title, source.TemplateKey, source.Fields?.GetRawText(), repository, derivedFrom));
            sourceReference = new RecordRef(null, SourceRef);
        }
        else
        {
            sourceReference = new RecordRef(bundle.SourceId, null);
        }

        NewCitation citation = bundle.Citation;
        operations.Add(new CreateCitationOperation(
            CitationRef, sourceReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate, citation.TemplateKey, citation.Fields?.GetRawText()));

        RecordRef citationReference = new(null, CitationRef);
        for (int index = 0; index < bundle.RecordPersons.Count; index++)
        {
            NewRecordPerson recordPerson = bundle.RecordPersons[index];
            operations.Add(new CreateRecordPersonOperation(RecordPersonRef(recordPerson.Ref), citationReference, index, recordPerson.NameAsWritten));
        }

        for (int index = 0; index < bundle.Claims.Count; index++)
        {
            NewClaim claim = bundle.Claims[index];
            string claimRef = ClaimRef(index);
            operations.Add(new CreateClaimOperation(
                claimRef, citationReference, index, claim.Type, claim.Value, claim.DateAsWritten, claim.PlaceAsWritten,
                claim.Informant, claim.Quality ?? Vocabulary.Undetermined, claim.Date));
            for (int position = 0; position < claim.Participants.Count; position++)
            {
                NewClaimParticipant participant = claim.Participants[position];
                operations.Add(new CreateClaimParticipantOperation(
                    null, new RecordRef(null, claimRef), new RecordRef(null, RecordPersonRef(participant.RecordPerson)),
                    participant.Role, participant.RoleAsWritten, participant.Principal, position));
            }
        }

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey), ct);

        Guid IdOf(string reference) => batch.Results.First(r => r.Ref == reference).RecordId;
        return new SourceBundleResult(
            batch.BatchId,
            bundle.SourceId ?? IdOf(SourceRef),
            IdOf(CitationRef),
            bundle.RecordPersons.Select(p => new RecordPersonId(p.Ref, IdOf(RecordPersonRef(p.Ref)))).ToList(),
            Enumerable.Range(0, bundle.Claims.Count).Select(i => IdOf(ClaimRef(i))).ToList());
    }

    private static string RecordPersonRef(string reference) => $"rp:{reference}";

    private static string ClaimRef(int index) => $"claim:{index}";

    private static void CheckParticipants(NewClaim claim, int index)
    {
        ParticipantRules.RequireList(claim.Participants, $"Claim {index}");

        if (claim.Type == Vocabulary.ParentChild)
        {
            bool shaped = claim.Participants.Count == 2
                && claim.Participants.Count(p => p.Role == Vocabulary.Parent) == 1
                && claim.Participants.Count(p => p.Role == Vocabulary.Child) == 1
                && claim.Participants[0].RecordPerson != claim.Participants[1].RecordPerson;
            if (!shaped)
            {
                throw new BatchRejectedException(
                    "invalid_participants",
                    $"Claim {index} is parent_child, so it needs exactly two participants: one parent and one child, on different record-persons.");
            }
        }
        else if (claim.Type == Vocabulary.Couple)
        {
            bool shaped = claim.Participants.Count == 2
                && claim.Participants.All(p => p.Role == Vocabulary.Spouse)
                && claim.Participants[0].RecordPerson != claim.Participants[1].RecordPerson;
            if (!shaped)
            {
                throw new BatchRejectedException(
                    "invalid_participants",
                    $"Claim {index} is a couple, so it needs exactly two participants, both with the role spouse, on different record-persons.");
            }
        }
        else
        {
            ParticipantRules.RequirePrincipals(claim.Participants, p => p.Principal, p => p.Role, claim.Type, $"Claim {index}");
        }
    }
}