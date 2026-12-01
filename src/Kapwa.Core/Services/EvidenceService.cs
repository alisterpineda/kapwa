using System.Text.Json;
using System.Text.Json.Nodes;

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

            BatchExecutor.CheckText(recordPerson.Ref, TextLimits.Short);
        }

        HashSet<string> refs = new(StringComparer.Ordinal);
        foreach (NewRecordPerson recordPerson in bundle.RecordPersons)
        {
            if (!refs.Add(recordPerson.Ref))
            {
                throw new BatchRejectedException("duplicate_ref", $"The record-person ref {recordPerson.Ref} is used more than once.");
            }
        }

        for (int index = 0; index < bundle.Claims.Count; index++)
        {
            CheckParticipants(bundle.Claims[index], index);
            foreach (NewClaimParticipant participant in bundle.Claims[index].Participants)
            {
                if (!refs.Contains(participant.RecordPerson))
                {
                    throw new BatchRejectedException("unknown_ref", $"The ref {participant.RecordPerson} does not name a record-person of the bundle.");
                }
            }
        }

        NewCitation citation = bundle.Citation;
        if (citation.ExternalId is { } externalId)
        {
            // The lookups below use the external ID and the source title, so they are checked first as the batch would check them.
            BatchExecutor.CheckExternalId(externalId.System, externalId.Value);
        }

        if (bundle.Source is { } newSource)
        {
            BatchExecutor.CheckRequiredText(newSource.Title, TextLimits.Short, "A source needs a title.");
        }

        string fingerprint = JsonSerializer.Serialize(new { treeId, bundle });
        BatchResult? stored = await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct);

        // Several live sources can share the bundle's title. The one that already holds the citation is the bundle's source,
        // and with no citation found it is the earliest.
        List<Source> titledSources = bundle.Source is { } titled
            ? await db.Sources.AsNoTracking().Where(s => s.Title == titled.Title).OrderBy(s => s.Id).ToListAsync(ct)
            : [];
        IReadOnlyList<Guid> candidateSourceIds = bundle.SourceId is { } givenSourceId ? [givenSourceId] : titledSources.Select(s => s.Id).ToList();

        Citation? found = await FindCitationAsync(citation, candidateSourceIds, ct);
        Source? existingSource = titledSources.FirstOrDefault(s => s.Id == found?.SourceId) ?? titledSources.FirstOrDefault();
        Guid? knownSourceId = bundle.SourceId ?? existingSource?.Id;
        if (found is not null && found.SourceId != knownSourceId)
        {
            throw new BatchRejectedException("citation_exists", "The citation already belongs to a different source.");
        }

        BatchResult? batch = null;
        if (stored is null)
        {
            List<BatchOperation> operations = found is null
                ? await NewBundleOperationsAsync(bundle, existingSource, ct)
                : await ReloadOperationsAsync(bundle, found, existingSource, ct);
            if (operations.Count > 0)
            {
                batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct);
            }
        }

        BatchResult? ran = stored ?? batch;
        Guid citationId = found?.Id
            ?? ran?.Results.FirstOrDefault(r => r.Ref == CitationRef)?.RecordId
            ?? throw new BatchRejectedException("record_not_found", "The citation of the replayed batch no longer exists.");
        bool created = ran is not null ? ran.Results.Any(r => r.Ref == CitationRef) : found is null;
        return await ResultAsync(bundle, ran?.BatchId, citationId, created, ct);
    }

    private async Task<Citation?> FindCitationAsync(NewCitation citation, IReadOnlyList<Guid> sourceIds, CancellationToken ct)
    {
        if (citation.ExternalId is { } externalId)
        {
            Guid? citationId = await db.ExternalIds.AsNoTracking()
                .Where(e => e.RecordType == BatchExecutor.CitationRecordType && e.System == externalId.System && e.Value == externalId.Value)
                .Select(e => (Guid?)e.RecordId)
                .FirstOrDefaultAsync(ct);
            if (citationId is { } id && await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) is { } byExternalId)
            {
                return byExternalId;
            }
        }

        if (BatchExecutor.HasAllLocators(citation.Film, citation.ImageNumber, citation.EntryNumber))
        {
            foreach (Guid sourceId in sourceIds)
            {
                Citation? atLocators = await BatchExecutor.CitationsAtLocators(db, sourceId, citation.Film, citation.ImageNumber, citation.EntryNumber).AsNoTracking()
                    .OrderBy(c => c.Id)
                    .FirstOrDefaultAsync(ct);
                if (atLocators is not null)
                {
                    return atLocators;
                }
            }
        }

        return null;
    }

    // The operations that load a bundle whose citation is not in the tree yet.
    private async Task<List<BatchOperation>> NewBundleOperationsAsync(SourceBundle bundle, Source? existingSource, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        RecordRef sourceReference = await AddSourceOperationsAsync(bundle, existingSource, operations, ct);

        NewCitation citation = bundle.Citation;
        operations.Add(new CreateCitationOperation(
            CitationRef, sourceReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate, citation.TemplateKey, citation.Fields?.GetRawText(),
            citation.ExternalId is not null));

        RecordRef citationReference = new(null, CitationRef);
        if (citation.ExternalId is { } externalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        Dictionary<string, RecordRef> recordPersons = [];
        for (int index = 0; index < bundle.RecordPersons.Count; index++)
        {
            NewRecordPerson recordPerson = bundle.RecordPersons[index];
            operations.Add(new CreateRecordPersonOperation(RecordPersonRef(recordPerson.Ref), citationReference, index, recordPerson.NameAsWritten));
            recordPersons[recordPerson.Ref] = new RecordRef(null, RecordPersonRef(recordPerson.Ref));
        }

        for (int index = 0; index < bundle.Claims.Count; index++)
        {
            AddClaimOperations(operations, bundle.Claims[index], index, citationReference, recordPersons);
        }

        return operations;
    }

    // The operations that bring a citation already in the tree up to the bundle: nothing for what is equal, an update for
    // what differs and a create for a position the tree lacks. What the bundle does not mention is left alone.
    private async Task<List<BatchOperation>> ReloadOperationsAsync(SourceBundle bundle, Citation found, Source? existingSource, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        await AddSourceOperationsAsync(bundle, existingSource, operations, ct);

        NewCitation citation = bundle.Citation;
        List<ExternalId> externalIds = await db.ExternalIds.AsNoTracking()
            .Where(e => e.RecordType == BatchExecutor.CitationRecordType && e.RecordId == found.Id)
            .ToListAsync(ct);
        bool hasExternalId = externalIds.Count > 0;
        if (citation.ExternalId is { } given && externalIds.Any(e => e.System == given.System && e.Value != given.Value))
        {
            // The citation was matched on its source and locators, but it is known under another external ID: the bundle is a different entry.
            throw new BatchRejectedException("citation_exists", "The citation with this film, image number and entry number already has a different external ID.");
        }

        RecordRef citationReference = new(found.Id, null);
        bool citationDiffers = found.Book != citation.Book || found.Folio != citation.Folio || found.FolioSide != citation.FolioSide
            || found.EntryNumber != citation.EntryNumber || found.Film != citation.Film || found.ImageNumber != citation.ImageNumber
            || found.Url != citation.Url || found.AccessDate != citation.AccessDate || found.TemplateKey != citation.TemplateKey
            || !FieldsEqual(found.Fields, citation.Fields);
        if (citationDiffers)
        {
            operations.Add(new UpdateCitationOperation(
                null, citationReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
                citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate, citation.TemplateKey, citation.Fields?.GetRawText(),
                hasExternalId || citation.ExternalId is not null));
        }

        if (citation.ExternalId is { } externalId && !hasExternalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        Dictionary<int, RecordPerson> recordPersonRows = await RecordPersonsByPositionAsync(found.Id, ct);
        Dictionary<string, RecordRef> recordPersons = [];
        for (int index = 0; index < bundle.RecordPersons.Count; index++)
        {
            NewRecordPerson recordPerson = bundle.RecordPersons[index];
            if (recordPersonRows.TryGetValue(index, out RecordPerson? row))
            {
                recordPersons[recordPerson.Ref] = new RecordRef(row.Id, null);
                if (row.NameAsWritten != recordPerson.NameAsWritten)
                {
                    operations.Add(new UpdateRecordPersonOperation(null, new RecordRef(row.Id, null), recordPerson.NameAsWritten));
                }
            }
            else
            {
                recordPersons[recordPerson.Ref] = new RecordRef(null, RecordPersonRef(recordPerson.Ref));
                operations.Add(new CreateRecordPersonOperation(RecordPersonRef(recordPerson.Ref), citationReference, index, recordPerson.NameAsWritten));
            }
        }

        Dictionary<int, Claim> claimRows = await ClaimsByPositionAsync(found.Id, ct);
        List<Guid> claimIds = claimRows.Values.Select(c => c.Id).ToList();
        ILookup<Guid, ClaimParticipant> participantRows = (await db.ClaimParticipants.AsNoTracking().Where(p => claimIds.Contains(p.ClaimId)).OrderBy(p => p.Id).ToListAsync(ct))
            .ToLookup(p => p.ClaimId);
        for (int index = 0; index < bundle.Claims.Count; index++)
        {
            NewClaim claim = bundle.Claims[index];
            if (!claimRows.TryGetValue(index, out Claim? row))
            {
                AddClaimOperations(operations, claim, index, citationReference, recordPersons);
                continue;
            }

            string quality = claim.Quality ?? Vocabulary.Undetermined;
            if (row.Type != claim.Type || row.Value != claim.Value || row.DateAsWritten != claim.DateAsWritten || row.PlaceAsWritten != claim.PlaceAsWritten
                || row.Informant != claim.Informant || row.Quality != quality || row.Date != claim.Date)
            {
                operations.Add(new UpdateClaimOperation(
                    null, new RecordRef(row.Id, null), claim.Type, claim.Value, claim.DateAsWritten, claim.PlaceAsWritten, claim.Informant, quality, claim.Date));
            }

            Dictionary<int, ClaimParticipant> existing = ByPosition(participantRows[row.Id], p => p.Position);
            for (int position = 0; position < claim.Participants.Count; position++)
            {
                NewClaimParticipant participant = claim.Participants[position];
                RecordRef recordPerson = recordPersons[participant.RecordPerson];
                if (!existing.TryGetValue(position, out ClaimParticipant? participantRow))
                {
                    operations.Add(new CreateClaimParticipantOperation(
                        null, new RecordRef(row.Id, null), recordPerson, participant.Role, participant.RoleAsWritten, participant.Principal, position));
                }
                else if (participantRow.RecordPersonId != recordPerson.Id || participantRow.Role != participant.Role
                    || participantRow.RoleAsWritten != participant.RoleAsWritten || participantRow.IsPrincipal != participant.Principal)
                {
                    operations.Add(new UpdateClaimParticipantOperation(
                        null, new RecordRef(participantRow.Id, null), recordPerson, participant.Role, participant.RoleAsWritten, participant.Principal));
                }
            }
        }

        return operations;
    }

    // The source of a bundle: a new one is created, and a live one with the title the bundle gives is updated when its values differ.
    // Returns the reference the citation uses.
    private async Task<RecordRef> AddSourceOperationsAsync(SourceBundle bundle, Source? existingSource, List<BatchOperation> operations, CancellationToken ct)
    {
        if (bundle.Source is not { } source)
        {
            return new RecordRef(bundle.SourceId, null);
        }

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
        string? fields = source.Fields?.GetRawText();
        if (existingSource is null)
        {
            operations.Add(new CreateSourceOperation(SourceRef, source.Title, source.TemplateKey, fields, repository, derivedFrom));
            return new RecordRef(null, SourceRef);
        }

        if (existingSource.TemplateKey != source.TemplateKey || !FieldsEqual(existingSource.Fields, source.Fields)
            || existingSource.RepositoryId != repository?.Id || (repository is { } named && named.Id is null)
            || existingSource.DerivedFromSourceId != derivedFrom?.Id)
        {
            operations.Add(new UpdateSourceOperation(null, new RecordRef(existingSource.Id, null), source.Title, source.TemplateKey, fields, repository, derivedFrom));
        }

        return new RecordRef(existingSource.Id, null);
    }

    private static void AddClaimOperations(List<BatchOperation> operations, NewClaim claim, int index, RecordRef citation, Dictionary<string, RecordRef> recordPersons)
    {
        string claimRef = ClaimRef(index);
        operations.Add(new CreateClaimOperation(
            claimRef, citation, index, claim.Type, claim.Value, claim.DateAsWritten, claim.PlaceAsWritten,
            claim.Informant, claim.Quality ?? Vocabulary.Undetermined, claim.Date));
        for (int position = 0; position < claim.Participants.Count; position++)
        {
            NewClaimParticipant participant = claim.Participants[position];
            operations.Add(new CreateClaimParticipantOperation(
                null, new RecordRef(null, claimRef), recordPersons[participant.RecordPerson], participant.Role, participant.RoleAsWritten, participant.Principal, position));
        }
    }

    // Built from the database, so a re-run sees the persons the record-persons are linked to now.
    private async Task<SourceBundleResult> ResultAsync(SourceBundle bundle, Guid? batchId, Guid citationId, bool created, CancellationToken ct)
    {
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        Dictionary<int, RecordPerson> recordPersonRows = await RecordPersonsByPositionAsync(citationId, ct);
        Dictionary<int, Claim> claimRows = await ClaimsByPositionAsync(citationId, ct);
        Dictionary<Guid, IdentityLink> links = await BatchExecutor.AssertedLinksAsync(db, recordPersonRows.Values.Select(r => r.Id).ToList(), ct);

        return new SourceBundleResult(
            batchId,
            sourceId,
            citationId,
            created,
            bundle.RecordPersons
                .Select((p, index) => new RecordPersonId(p.Ref, recordPersonRows[index].Id, links.TryGetValue(recordPersonRows[index].Id, out IdentityLink? link) ? link.PersonId : null))
                .ToList(),
            Enumerable.Range(0, bundle.Claims.Count).Select(i => claimRows[i].Id).ToList());
    }

    private async Task<Dictionary<int, RecordPerson>> RecordPersonsByPositionAsync(Guid citationId, CancellationToken ct) =>
        ByPosition(await db.RecordPersons.AsNoTracking().Where(r => r.CitationId == citationId).OrderBy(r => r.Id).ToListAsync(ct), r => r.Position);

    private async Task<Dictionary<int, Claim>> ClaimsByPositionAsync(Guid citationId, CancellationToken ct) =>
        ByPosition(await db.Claims.AsNoTracking().Where(c => c.CitationId == citationId).OrderBy(c => c.Id).ToListAsync(ct), c => c.Position);

    // The row at each position: the first of the rows as given, should two share one.
    private static Dictionary<int, T> ByPosition<T>(IEnumerable<T> rows, Func<T, int> position) =>
        rows.GroupBy(position).ToDictionary(g => g.Key, g => g.First());

    // Fields compare as parsed JSON, not as text.
    private static bool FieldsEqual(string? stored, JsonElement? given) =>
        stored is null || given is null
            ? stored is null && given is null
            : JsonNode.DeepEquals(JsonNode.Parse(stored), JsonNode.Parse(given.Value.GetRawText()));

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
            ParticipantRules.RequirePrincipals(claim.Participants, p => p.Principal, p => p.Role, p => p.RecordPerson, claim.Type, $"Claim {index}");
        }
    }
}