using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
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
    private const string CitationNameRef = "citationName";
    private const string PersonRef = "person";
    private const string PersonNameRef = "personName";
    private const string FactRef = "fact";
    private const string RelationshipRef = "relationship";
    private const string LinkRef = "citationLink";

    public async Task<CreatedCitation> CreateCitationAsync(Actor actor, NewHandCitation entry, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (entry is null)
        {
            throw new BatchRejectedException("invalid_value", "Give either an existing source or a new source, with the citation, not both and not neither.");
        }

        List<BatchOperation> operations = [];
        await AddCitationOperationsAsync(db, entry.SourceId, entry.Source, entry.Citation, operations, ct);

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        (Guid citationId, Guid sourceId) = await CreatedCitationAsync(db, batch, ct);
        return new CreatedCitation(citationId, sourceId);
    }

    // Adds the operations that make an entry's citation under the ref CitationRef, with its record ID when it has one: under the
    // existing source, or under a new one, whose repository is the stored one of that name or a new one.
    internal static async Task<RecordRef> AddCitationOperationsAsync(
        KapwaDbContext db, Guid? sourceId, NewSource? newSource, NewCitation citation, List<BatchOperation> operations, CancellationToken ct)
    {
        if (citation is null || (sourceId is null) == (newSource is null))
        {
            throw new BatchRejectedException("invalid_value", "Give either an existing source or a new source, with the citation, not both and not neither.");
        }

        RecordRef source;
        if (newSource is not null)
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
            source = new RecordRef(sourceId, null);
        }

        operations.Add(new CreateCitationOperation(
            CitationRef, source, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate,
            citation.ExternalId is not null, citation.Notes));
        RecordRef reference = new(null, CitationRef);
        if (citation.ExternalId is { } externalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, reference, externalId.System, externalId.Value));
        }

        return reference;
    }

    // The entry and the source a batch holding the operations of AddCitationOperationsAsync made or used.
    internal static async Task<(Guid CitationId, Guid SourceId)> CreatedCitationAsync(KapwaDbContext db, BatchResult batch, CancellationToken ct)
    {
        Guid citationId = batch.Results.First(r => r.Ref == CitationRef).RecordId;
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        return (citationId, sourceId);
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

    public async Task<AddedCitationName> AddNameAsync(Actor actor, Guid citationId, string nameAsWritten, string? description, PersonChoice? person, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await RequireCitationAsync(citationId, ct);
        List<BatchOperation> operations = [];
        RecordRef? personRef = await PersonOperationsAsync(person, operations, ct);
        int position = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
        operations.Add(new CreateCitationNameOperation(CitationNameRef, new RecordRef(citationId, null), position, nameAsWritten, description, personRef));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedCitationName(batch.Results.First(r => r.Ref == CitationNameRef).RecordId, PersonIdOf(batch, person));
    }

    public async Task<AddedCitedConclusion> AddFactAsync(Actor actor, Guid citationId, NewCitedFact cited, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (cited is null || (cited.Fact is null) == (cited.FactId is null))
        {
            throw new BatchRejectedException("invalid_value", "Give either a new fact or the ID of a fact already in the tree, not both and not neither.");
        }

        await RequireCitationAsync(citationId, ct);
        List<BatchOperation> operations = [];
        RecordRef fact;
        bool created = cited.Fact is not null;
        if (cited.Fact is { } newFact)
        {
            ConclusionService.CheckParticipants(newFact);
            int order = newFact.Order
                ?? await EvidenceService.NextOrderAsync(db, new RecordRef(newFact.Participants[0].PersonId, null), newFact.Type, [], ct);
            fact = new RecordRef(null, FactRef);
            operations.AddRange(ConclusionService.FactOperations(newFact, FactRef, order));
        }
        else
        {
            fact = new RecordRef(cited.FactId, null);
        }

        int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: true, ct);
        operations.Add(new CreateCitationLinkOperation(LinkRef, new RecordRef(citationId, null), position, fact, null, cited.Quote, cited.Note, created));
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedCitedConclusion(
            cited.FactId ?? batch.Results.First(r => r.Ref == FactRef).RecordId,
            batch.Results.First(r => r.Ref == LinkRef).RecordId,
            created);
    }

    public async Task<AddedCitedConclusion> AddRelationshipAsync(Actor actor, Guid citationId, NewCitedRelationship cited, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (cited is null || string.IsNullOrEmpty(cited.Kind))
        {
            throw new BatchRejectedException("invalid_value", "The relationship needs a kind.");
        }

        if (cited.FromPersonId == cited.ToPersonId)
        {
            throw new BatchRejectedException("invalid_participants", "A relationship joins two different people.");
        }

        await RequireCitationAsync(citationId, ct);
        List<BatchOperation> operations = [];
        RecordRef from = new(cited.FromPersonId, null);
        RecordRef to = new(cited.ToPersonId, null);
        RecordRef? existing = await EvidenceService.ExistingRelationshipAsync(db, cited.Kind, from, to, ct);
        bool created = existing is null;
        RecordRef relationship = existing ?? new RecordRef(null, RelationshipRef);
        if (created)
        {
            operations.Add(new CreateRelationshipOperation(
                RelationshipRef,
                cited.Kind,
                from,
                to,
                cited.RelationshipType ?? Vocabulary.DefaultRelationshipType(cited.Kind),
                cited.Status ?? Vocabulary.DefaultRelationshipStatus(cited.Kind)));
        }

        int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: false, ct);
        operations.Add(new CreateCitationLinkOperation(LinkRef, new RecordRef(citationId, null), position, null, relationship, cited.Quote, cited.Note, created));
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedCitedConclusion(
            existing?.Id ?? batch.Results.First(r => r.Ref == RelationshipRef).RecordId,
            batch.Results.First(r => r.Ref == LinkRef).RecordId,
            created);
    }

    public async Task UpdateNameAsync(Actor actor, Guid citationNameId, string nameAsWritten, string? description, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UpdateCitationNameOperation(null, new RecordRef(citationNameId, null), nameAsWritten, description)], null), ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid citationNameId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new DeleteRecordOperation(null, BatchExecutor.CitationNameRecordType, new RecordRef(citationNameId, null))], null), ct);
    }

    public async Task<Guid> LinkNameAsync(Actor actor, Guid citationNameId, PersonChoice person, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        List<BatchOperation> operations = [];
        RecordRef personRef = await PersonOperationsAsync(person, operations, ct)
            ?? throw PersonChoiceRefused();
        operations.Add(new LinkCitationNameOperation(null, new RecordRef(citationNameId, null), personRef));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return PersonIdOf(batch, person) ?? throw new InvalidOperationException("The link names no person.");
    }

    public async Task UnlinkNameAsync(Actor actor, Guid citationNameId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, new BatchRequest([new UnlinkCitationNameOperation(null, new RecordRef(citationNameId, null))], null), ct);
    }

    private async Task RequireCitationAsync(Guid citationId, CancellationToken ct)
    {
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The entry does not exist.");
        }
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

public sealed record AddedCitationName(Guid Id, Guid? PersonId);

public sealed record AddedCitedConclusion(Guid TargetId, Guid CitationLinkId, bool Created);
