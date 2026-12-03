using Kapwa.Core.Batches;
using Kapwa.Core.Evidence;
using Kapwa.Core.Links;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class EntryEditService(BatchExecutor executor, ConclusionService conclusions, KapwaDbContext db)
{
    private const string RepositoryRef = "repository";
    private const string SourceRef = "source";
    private const string CitationRef = "citation";
    private const string EntryNameRef = "entryName";
    private const string PersonRef = "person";
    private const string PersonNameRef = "personName";

    public async Task<CreatedCitation> CreateCitationAsync(Actor actor, NewHandCitation entry, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (entry is null || entry.Citation is null || (entry.SourceId is null) == (entry.Source is null))
        {
            throw new BatchRejectedException("invalid_value", "Give either an existing source or a new source, with the citation, not both and not neither.");
        }

        List<BatchOperation> operations = [];
        RecordRef source;
        if (entry.Source is { } newSource)
        {
            RecordRef? repository = null;
            if (newSource.RepositoryName is { } repositoryName)
            {
                BatchExecutor.CheckText(repositoryName, TextLimits.Short);
                if (await EvidenceService.FindRepositoryIdAsync(db, repositoryName, ct) is { } existingId)
                {
                    repository = new RecordRef(existingId, null);
                }
                else
                {
                    operations.Add(new CreateRepositoryOperation(RepositoryRef, repositoryName));
                    repository = new RecordRef(null, RepositoryRef);
                }
            }

            operations.Add(new CreateSourceOperation(SourceRef, newSource.Title, repository, null, newSource.Notes));
            source = new RecordRef(null, SourceRef);
        }
        else
        {
            source = new RecordRef(entry.SourceId, null);
        }

        NewCitation citation = entry.Citation;
        operations.Add(new CreateCitationOperation(
            CitationRef, source, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate,
            citation.ExternalId is not null, citation.Notes));
        if (citation.ExternalId is { } externalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, new RecordRef(null, CitationRef), externalId.System, externalId.Value));
        }

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        Guid citationId = batch.Results.First(r => r.Ref == CitationRef).RecordId;
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        return new CreatedCitation(citationId, sourceId);
    }

    public async Task UpdateCitationAsync(Actor actor, Guid citationId, NewCitation citation, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (citation is null)
        {
            throw new BatchRejectedException("invalid_value", "The citation is required.");
        }

        bool hasExternalId = await db.ExternalIds.AnyAsync(e => e.RecordType == BatchExecutor.CitationRecordType && e.RecordId == citationId, ct);
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateCitationOperation(
            null, new RecordRef(citationId, null), citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate, hasExternalId, citation.Notes)], null), ct);
    }

    public async Task UpdateSourceAsync(Actor actor, Guid sourceId, string title, string? notes, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        Source stored = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId, ct)
            ?? throw new BatchRejectedException("record_not_found", "The source does not exist.");
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateSourceOperation(
            null,
            new RecordRef(sourceId, null),
            title,
            stored.RepositoryId is { } repositoryId ? new RecordRef(repositoryId, null) : null,
            stored.DerivedFromSourceId is { } derivedFromId ? new RecordRef(derivedFromId, null) : null,
            notes)], null), ct);
    }

    public async Task<AddedEntryName> AddNameAsync(Actor actor, Guid citationId, string nameAsWritten, string? description, PersonChoice? person, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The entry does not exist.");
        }

        List<BatchOperation> operations = [];
        RecordRef? personRef = await PersonOperationsAsync(person, operations, ct);
        int position = (await db.EntryNames.IgnoreQueryFilters().Where(e => e.CitationId == citationId).Select(e => (int?)e.Position).MaxAsync(ct)) + 1 ?? 0;
        operations.Add(new CreateEntryNameOperation(EntryNameRef, new RecordRef(citationId, null), position, nameAsWritten, description, personRef));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedEntryName(batch.Results.First(r => r.Ref == EntryNameRef).RecordId, PersonIdOf(batch, person));
    }

    public async Task UpdateNameAsync(Actor actor, Guid entryNameId, string nameAsWritten, string? description, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateEntryNameOperation(null, new RecordRef(entryNameId, null), nameAsWritten, description)], null), ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid entryNameId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new DeleteRecordOperation(null, BatchExecutor.EntryNameRecordType, new RecordRef(entryNameId, null))], null), ct);
    }

    public async Task<Guid> LinkNameAsync(Actor actor, Guid entryNameId, PersonChoice person, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        List<BatchOperation> operations = [];
        RecordRef personRef = await PersonOperationsAsync(person, operations, ct)
            ?? throw PersonChoiceRefused();
        operations.Add(new LinkEntryNameOperation(null, new RecordRef(entryNameId, null), personRef));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return PersonIdOf(batch, person) ?? throw new InvalidOperationException("The link names no person.");
    }

    public async Task UnlinkNameAsync(Actor actor, Guid entryNameId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UnlinkEntryNameOperation(null, new RecordRef(entryNameId, null))], null), ct);
    }

    // Adds the operations that make a new person, when the choice is one, and returns the reference to the person;
    // null when there is no choice. A choice must hold exactly one of an existing person and a new one.
    private async Task<RecordRef?> PersonOperationsAsync(PersonChoice? choice, List<BatchOperation> operations, CancellationToken ct)
    {
        if (choice is null)
        {
            return null;
        }

        if ((choice.PersonId is null) == (choice.Person is null))
        {
            throw PersonChoiceRefused();
        }

        if (choice.Person is { } newPerson)
        {
            operations.AddRange(conclusions.PersonOperations(newPerson, PersonRef, PersonNameRef));
            return new RecordRef(null, PersonRef);
        }

        Guid personId = choice.PersonId!.Value;
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        return new RecordRef(personId, null);
    }

    private static BatchRejectedException PersonChoiceRefused() =>
        new("invalid_value", "Give either an existing person or a new person, not both and not neither.");

    private static Guid? PersonIdOf(BatchResult batch, PersonChoice? choice) =>
        choice is null ? null : choice.PersonId ?? batch.Results.First(r => r.Ref == PersonRef).RecordId;
}

public sealed record CreatedCitation(Guid Id, Guid SourceId);

public sealed record AddedEntryName(Guid Id, Guid? PersonId);
