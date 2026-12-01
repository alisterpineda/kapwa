using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

namespace Kapwa.Core.Services;

public class EvidenceService(BatchExecutor executor)
{
    private const string SourceRef = "source";
    private const string CitationRef = "citation";

    public async Task<SourceBundleResult> AddSourceBundleAsync(Actor actor, Guid treeId, SourceBundle bundle, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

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
            operations.Add(new CreateSourceOperation(SourceRef, source.Title, source.TemplateKey, source.Fields?.GetRawText()));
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
                claim.Informant, claim.Quality ?? Vocabulary.Undetermined));
            foreach (NewClaimParticipant participant in claim.Participants)
            {
                operations.Add(new CreateClaimParticipantOperation(
                    null, new RecordRef(null, claimRef), new RecordRef(null, RecordPersonRef(participant.RecordPerson)),
                    participant.Role, participant.RoleAsWritten, participant.Principal));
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
        if (claim.Participants is null || claim.Participants.Contains(null!))
        {
            throw new BatchRejectedException("invalid_participants", $"Claim {index} needs a list of participants, none of them null.");
        }

        if (claim.Type == Vocabulary.ParentChild)
        {
            bool shaped = claim.Participants.Count == 2
                && claim.Participants.Count(p => p.Role == Vocabulary.Parent) == 1
                && claim.Participants.Count(p => p.Role == Vocabulary.Child) == 1;
            if (!shaped)
            {
                throw new BatchRejectedException(
                    "invalid_participants",
                    $"Claim {index} is parent_child, so it needs exactly two participants: one parent and one child.");
            }
        }
        else if (claim.Participants.Count(p => p.Principal) != 1)
        {
            throw new BatchRejectedException("invalid_participants", $"Claim {index} needs exactly one principal participant.");
        }
    }
}