using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonEditService(BatchExecutor executor, ConclusionService conclusions, KapwaDbContext db)
{
    private const string NameRef = "name";
    private const string RelativeRef = "relative";
    private const string RelativeNameRef = "relativeName";
    private const string RelationshipRef = "relationship";

    public async Task UpdateAsync(Actor actor, Guid personId, string sex, string livingStatus, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        await executor.ExecuteAsync(actor, Batch(new UpdatePersonOperation(null, new RecordRef(personId, null), sex, livingStatus)), ct);
    }

    public async Task<Guid> AddNameAsync(Actor actor, Guid personId, NewPersonName name, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        IReadOnlyList<NewNamePart> parts = ConclusionService.CheckedParts(name.NameParts);
        int order = (await db.PersonNames.Where(n => n.PersonId == personId).Select(n => (int?)n.Order).MaxAsync(ct)) + 1 ?? 0;
        List<BatchOperation> operations =
        [
            new CreatePersonNameOperation(NameRef, new RecordRef(personId, null), name.NameAsWritten, order, ConclusionService.SortKey(parts)),
        ];
        operations.AddRange(ConclusionService.PartOperations(parts, new RecordRef(null, NameRef)));
        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return batch.Results.First(r => r.Ref == NameRef).RecordId;
    }

    public async Task UpdateNameAsync(Actor actor, Guid nameId, NewPersonName name, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        IReadOnlyList<NewNamePart> parts = ConclusionService.CheckedParts(name.NameParts);
        PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
            ?? throw new BatchRejectedException("record_not_found", "The name does not exist.");
        List<NamePart> old = await db.NameParts.Where(p => p.PersonNameId == nameId).OrderBy(p => p.Position).ToListAsync(ct);

        RecordRef reference = new(nameId, null);
        List<BatchOperation> operations =
        [
            new UpdatePersonNameOperation(null, reference, name.NameAsWritten, stored.Order, ConclusionService.SortKey(parts)),
        ];
        bool same = old.Count == parts.Count
            && old.Select((p, i) => p.Type == parts[i].Type && p.Value == parts[i].Value).All(x => x);
        if (!same)
        {
            operations.AddRange(old.Select(p => new DeleteRecordOperation(null, BatchExecutor.NamePartRecordType, new RecordRef(p.Id, null))));
            operations.AddRange(ConclusionService.PartOperations(parts, reference));
        }

        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid nameId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
            ?? throw new BatchRejectedException("record_not_found", "The name does not exist.");
        if (await db.PersonNames.CountAsync(n => n.PersonId == stored.PersonId, ct) <= 1)
        {
            throw new BatchRejectedException("name_required", "A person must keep one name.");
        }

        List<BatchOperation> operations = await db.NameParts.Where(p => p.PersonNameId == nameId)
            .Select(p => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.NamePartRecordType, new RecordRef(p.Id, null)))
            .ToListAsync(ct);
        operations.Add(new DeleteRecordOperation(null, BatchExecutor.PersonNameRecordType, new RecordRef(nameId, null)));
        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
    }

    public async Task DeleteAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        List<BatchOperation> operations = [];
        static RecordRef At(Guid id) => new(id, null);

        foreach (Guid entryNameId in await db.EntryNames.Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct))
        {
            operations.Add(new UnlinkEntryNameOperation(null, At(entryNameId)));
        }

        List<Guid> factIds = await db.FactParticipants.Where(p => p.PersonId == personId).Select(p => p.FactId).Distinct().ToListAsync(ct);
        foreach (Guid factId in factIds)
        {
            operations.AddRange(await ConclusionEditService.FactDeleteOperationsAsync(db, factId, ct));
        }

        foreach (Guid relationshipId in await db.Relationships.Where(r => r.FromPersonId == personId || r.ToPersonId == personId).Select(r => r.Id).ToListAsync(ct))
        {
            operations.AddRange(await ConclusionEditService.RelationshipDeleteOperationsAsync(db, relationshipId, ct));
        }

        operations.AddRange((await db.ExternalIds.Where(e => e.RecordType == BatchExecutor.PersonRecordType && e.RecordId == personId).Select(e => e.Id).ToListAsync(ct))
            .Select(id => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.ExternalIdRecordType, At(id))));

        foreach (Guid nameId in await db.PersonNames.Where(n => n.PersonId == personId).Select(n => n.Id).ToListAsync(ct))
        {
            operations.AddRange((await db.NameParts.Where(p => p.PersonNameId == nameId).Select(p => p.Id).ToListAsync(ct))
                .Select(id => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.NamePartRecordType, At(id))));
            operations.Add(new DeleteRecordOperation(null, BatchExecutor.PersonNameRecordType, At(nameId)));
        }

        operations.Add(new DeleteRecordOperation(null, BatchExecutor.PersonRecordType, At(personId)));

        try
        {
            await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        }
        catch (BatchRejectedException rejected) when (rejected.Code == "too_many_operations")
        {
            throw new BatchRejectedException(rejected.Code, "This person has too much attached to delete in one go. Remove some facts first.");
        }
    }

    public async Task<AddedRelative> AddRelativeAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (relative.Relation is not (Vocabulary.Parent or Vocabulary.Spouse or Vocabulary.Child))
        {
            throw new BatchRejectedException("invalid_value", "The relation must be parent, spouse or child.");
        }

        if ((relative.PersonId is null) == (relative.Person is null))
        {
            throw new BatchRejectedException("invalid_value", "Give either an existing person or a new person, not both and not neither.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        if (relative.PersonId is { } existingId)
        {
            if (!await db.Persons.AnyAsync(p => p.Id == existingId, ct))
            {
                throw new BatchRejectedException("record_not_found", "The relative does not exist.");
            }

            bool exists = relative.Relation switch
            {
                Vocabulary.Parent => await db.Relationships.AnyAsync(r => r.Kind == Vocabulary.ParentChild && r.FromPersonId == existingId && r.ToPersonId == personId, ct),
                Vocabulary.Child => await db.Relationships.AnyAsync(r => r.Kind == Vocabulary.ParentChild && r.FromPersonId == personId && r.ToPersonId == existingId, ct),
                _ => await db.Relationships.AnyAsync(r => r.Kind == Vocabulary.Couple
                    && ((r.FromPersonId == personId && r.ToPersonId == existingId) || (r.FromPersonId == existingId && r.ToPersonId == personId)), ct),
            };
            if (exists)
            {
                throw new BatchRejectedException("relationship_exists", "That person already has this relationship with them.");
            }
        }

        List<BatchOperation> operations = [];
        RecordRef other;
        if (relative.Person is { } person)
        {
            operations.AddRange(conclusions.PersonOperations(person, RelativeRef, RelativeNameRef));
            other = new RecordRef(null, RelativeRef);
        }
        else
        {
            other = new RecordRef(relative.PersonId, null);
        }

        RecordRef page = new(personId, null);
        string kind = relative.Relation == Vocabulary.Spouse ? Vocabulary.Couple : Vocabulary.ParentChild;
        (RecordRef from, RecordRef to) = relative.Relation == Vocabulary.Parent ? (other, page) : (page, other);
        operations.Add(new CreateRelationshipOperation(
            RelationshipRef,
            kind,
            from,
            to,
            relative.RelationshipType ?? Vocabulary.DefaultRelationshipType(kind),
            relative.Status ?? Vocabulary.DefaultRelationshipStatus(kind)));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedRelative(
            batch.Results.First(r => r.Ref == RelationshipRef).RecordId,
            relative.PersonId ?? batch.Results.First(r => r.Ref == RelativeRef).RecordId);
    }

    public async Task OrderNamesAsync(Actor actor, Guid personId, IReadOnlyList<Guid> nameIds, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (nameIds is null)
        {
            throw new BatchRejectedException("invalid_value", "The order must list the person's names.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        List<PersonName> names = await db.PersonNames.Where(n => n.PersonId == personId).ToListAsync(ct);
        if (nameIds.Count != names.Count || nameIds.Distinct().Count() != nameIds.Count || !names.All(n => nameIds.Contains(n.Id)))
        {
            throw new BatchRejectedException("invalid_value", "The order must list each of the person's names exactly once.");
        }

        List<BatchOperation> operations = [];
        for (int index = 0; index < nameIds.Count; index++)
        {
            PersonName name = names.First(n => n.Id == nameIds[index]);
            if (name.Order != index)
            {
                operations.Add(new UpdatePersonNameOperation(null, new RecordRef(name.Id, null), name.NameAsWritten, index, name.SortKey));
            }
        }

        if (operations.Count > 0)
        {
            await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        }
    }

    private static BatchRequest Batch(BatchOperation operation) => new([operation], null);
}

public sealed record AddedRelative(Guid RelationshipId, Guid PersonId);
