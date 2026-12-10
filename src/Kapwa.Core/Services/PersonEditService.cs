using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonEditService(BatchExecutor executor, ConclusionService conclusions, KapwaDbContext db)
{
    private const string NameRef = "name";
    private const string RelativeRef = "relative";
    private const string RelativeNameRef = "relativeName";
    private const string RelationshipRef = "relationship";
    private const string FactRef = "fact";
    private const string LinkRef = "link";

    // The most citations a fact or relationship added from a person's page can cite in its first batch.
    public const int MaxCitations = 20;

    public async Task UpdateAsync(Actor actor, Guid personId, string sex, string livingStatus, CancellationToken ct)
    {
        await executor.ExecuteAsync(actor, Batch(new UpdatePersonOperation(null, new RecordRef(personId, null), sex, livingStatus)), ct);
    }

    public async Task<Guid> AddNameAsync(Actor actor, Guid personId, NewPersonName name, CancellationToken ct)
    {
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
        PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
            ?? throw new BatchRejectedException("record_not_found", "The name does not exist.");
        List<BatchOperation> operations = await db.NameParts.Where(p => p.PersonNameId == nameId)
            .Select(p => (BatchOperation)new DeleteRecordOperation(null, BatchExecutor.NamePartRecordType, new RecordRef(p.Id, null)))
            .ToListAsync(ct);
        operations.Add(new DeleteRecordOperation(null, BatchExecutor.PersonNameRecordType, new RecordRef(nameId, null)));
        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
    }

    public async Task DeleteAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        List<BatchOperation> operations = [];
        static RecordRef At(Guid id) => new(id, null);

        foreach (Guid citationNameId in await db.CitationNames.Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct))
        {
            operations.Add(new UnlinkCitationNameOperation(null, At(citationNameId)));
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

    // A fact about one person, in the role its type gives them, cited in the same batch by each existing citation given.
    public async Task<AddedPersonFact> AddFactAsync(Actor actor, Guid personId, NewPersonFact fact, CancellationToken ct)
    {
        if (fact is null)
        {
            throw new BatchRejectedException("invalid_value", "The fact is missing.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        BatchExecutor.CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
        FactTypeDefinition definition = Vocabulary.FactTypeDefinitionOf(fact.Type)!;
        if (definition.People == Vocabulary.Pair)
        {
            throw new BatchRejectedException("invalid_value", "A marriage is added with Add spouse.");
        }

        int order = await EvidenceService.NextOrderAsync(db, new RecordRef(personId, null), fact.Type, [], ct);
        List<BatchOperation> operations =
        [
            .. ConclusionService.FactOperations(
                new NewFact(fact.Type, [new NewFactParticipant(personId, definition.Role)], fact.Value, fact.Date, fact.PlaceId, null, fact.Notes), FactRef, order),
        ];
        List<string> linkRefs = await CiteAsync(operations, fact.Citations, fact: true, ct);

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedPersonFact(batch.Results.First(r => r.Ref == FactRef).RecordId, LinkIds(batch, linkRefs));
    }

    public async Task<AddedRelative> AddRelativeAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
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

        if (relative.PersonId is { } existingId && !await db.Persons.AnyAsync(p => p.Id == existingId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The relative does not exist.");
        }

        return relative.Relation == Vocabulary.Spouse
            ? await AddSpouseAsync(actor, personId, relative, ct)
            : await AddParentOrChildAsync(actor, personId, relative, ct);
    }

    // A spouse is added as an undated marriage fact that cites nothing, with the two people as its spouses.
    private async Task<AddedRelative> AddSpouseAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        if (relative.RelationshipType is not null || relative.Status is not null)
        {
            throw new BatchRejectedException("invalid_value", "A marriage has no relationship type or status.");
        }

        if (relative.Citations is { Count: > 0 })
        {
            throw new BatchRejectedException("invalid_value", "A marriage added here cites nothing; cite it from the citation's page.");
        }

        if (relative.PersonId is { } existingId)
        {
            if (existingId == personId)
            {
                throw new BatchRejectedException("invalid_participants", "A marriage needs two different people.");
            }

            if (await db.Facts.AnyAsync(f => f.Type == Vocabulary.Marriage
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == personId)
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == existingId), ct))
            {
                throw AlreadyRelated();
            }
        }

        (List<BatchOperation> operations, RecordRef other) = RelativeOperations(relative);
        RecordRef page = new(personId, null);
        int order = await EvidenceService.NextOrderAsync(db, page, Vocabulary.Marriage, [], ct);
        operations.AddRange(ConclusionService.FactOperations(
            new CreateFactOperation(FactRef, Vocabulary.Marriage, null, null, null, Order: order),
            [(page, Vocabulary.Spouse, null), (other, Vocabulary.Spouse, null)]));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedRelative(null, batch.Results.First(r => r.Ref == FactRef).RecordId, RelativeId(relative, batch));
    }

    private async Task<AddedRelative> AddParentOrChildAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        bool isParent = relative.Relation == Vocabulary.Parent;
        if (relative.PersonId is { } existingId)
        {
            (Guid fromId, Guid toId) = isParent ? (existingId, personId) : (personId, existingId);
            if (await db.Relationships.AnyAsync(r => r.FromPersonId == fromId && r.ToPersonId == toId, ct))
            {
                throw AlreadyRelated();
            }
        }

        (List<BatchOperation> operations, RecordRef other) = RelativeOperations(relative);
        RecordRef page = new(personId, null);
        (RecordRef from, RecordRef to) = isParent ? (other, page) : (page, other);
        operations.Add(new CreateRelationshipOperation(
            RelationshipRef,
            from,
            to,
            relative.RelationshipType ?? Vocabulary.DefaultRelationshipType,
            relative.Status ?? Vocabulary.DefaultRelationshipStatus));

        await CiteAsync(operations, relative.Citations, fact: false, ct);

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        return new AddedRelative(batch.Results.First(r => r.Ref == RelationshipRef).RecordId, null, RelativeId(relative, batch));
    }

    // The operations that create the relative when they are new, and the reference the rest of the batch names them by.
    private (List<BatchOperation> Operations, RecordRef Other) RelativeOperations(NewRelative relative) =>
        relative.Person is { } person
            ? ([.. conclusions.PersonOperations(person, RelativeRef, RelativeNameRef)], new RecordRef(null, RelativeRef))
            : ([], new RecordRef(relative.PersonId, null));

    private static Guid RelativeId(NewRelative relative, BatchResult batch) =>
        relative.PersonId ?? batch.Results.First(r => r.Ref == RelativeRef).RecordId;

    private static BatchRejectedException AlreadyRelated() =>
        new("relationship_exists", "That person already has this relationship with them.");

    public async Task OrderNamesAsync(Actor actor, Guid personId, IReadOnlyList<Guid> nameIds, CancellationToken ct)
    {
        if (nameIds is null)
        {
            throw new BatchRejectedException("invalid_value", "The order must list the person's names.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        Dictionary<Guid, PersonName> names = await db.PersonNames.Where(n => n.PersonId == personId).ToDictionaryAsync(n => n.Id, ct);
        List<(Guid Id, int Order)> moved = MovedPositions(nameIds, names.Values.Select(n => (n.Id, n.Order)).ToList())
            ?? throw new BatchRejectedException("invalid_value", "The order must list each of the person's names exactly once.");

        await ExecuteIfAnyAsync(
            actor,
            moved.Select(m => new UpdatePersonNameOperation(null, new RecordRef(m.Id, null), names[m.Id].NameAsWritten, m.Order, names[m.Id].SortKey)),
            ct);
    }

    public async Task OrderFactsAsync(Actor actor, Guid personId, IReadOnlyList<Guid> factIds, CancellationToken ct)
    {
        if (factIds is null || factIds.Count == 0)
        {
            throw new BatchRejectedException("invalid_value", "The order must list the person's facts of one type.");
        }

        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The person does not exist.");
        }

        List<Fact> facts = await ReadQueries.OwnFactParticipants(db, [personId])
            .Join(db.Facts.AsNoTracking(), p => p.FactId, f => f.Id, (p, f) => f)
            .Distinct()
            .ToListAsync(ct);
        string? type = facts.FirstOrDefault(f => f.Id == factIds[0])?.Type;
        List<(Guid Id, int Order)> moved = MovedPositions(factIds, facts.Where(f => f.Type == type).Select(f => (f.Id, f.Order)).ToList())
            ?? throw new BatchRejectedException("invalid_value", "The order must list each of the person's facts of one type exactly once.");

        await ExecuteIfAnyAsync(actor, moved.Select(m => new UpdateFactOrderOperation(null, new RecordRef(m.Id, null), m.Order)), ct);
    }

    // The items whose position in a requested order differs from their order now, each with its new position; null unless
    // the requested order lists each item exactly once and nothing else.
    private static List<(Guid Id, int Order)>? MovedPositions(IReadOnlyList<Guid> requested, IReadOnlyList<(Guid Id, int Order)> items)
    {
        if (requested.Count != items.Count || requested.Distinct().Count() != requested.Count || !items.All(i => requested.Contains(i.Id)))
        {
            return null;
        }

        return requested
            .Select((id, index) => (Id: id, Order: index))
            .Where(m => items.First(i => i.Id == m.Id).Order != m.Order)
            .ToList();
    }

    // Runs the operations as one batch, and nothing when there are none.
    private async Task ExecuteIfAnyAsync(Actor actor, IEnumerable<BatchOperation> operations, CancellationToken ct)
    {
        List<BatchOperation> list = operations.ToList();
        if (list.Count > 0)
        {
            await executor.ExecuteAsync(actor, new BatchRequest(list, null), ct);
        }
    }

    private static BatchRequest Batch(BatchOperation operation) => new([operation], null);

    // Cites the fact or relationship the batch creates by each existing citation given, once each, after that citation's
    // last link of its kind; answers the batch references of the links, in the order the citations were given.
    private async Task<List<string>> CiteAsync(List<BatchOperation> operations, IReadOnlyList<ExistingCitation>? citations, bool fact, CancellationToken ct)
    {
        if (citations is null)
        {
            return [];
        }

        if (citations.Any(c => c is null))
        {
            throw new BatchRejectedException("invalid_value", "Each citation must give its ID.");
        }

        List<Guid> citationIds = citations.Select(c => c.CitationId).Distinct().ToList();
        if (citationIds.Count > MaxCitations)
        {
            throw new BatchRejectedException("invalid_value", $"Cite at most {MaxCitations} citations at once.");
        }

        RecordRef created = new(null, fact ? FactRef : RelationshipRef);
        List<string> refs = [];
        foreach (Guid citationId in citationIds)
        {
            int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact, ct);
            string linkRef = $"{LinkRef}{refs.Count}";
            operations.Add(new CreateCitationLinkOperation(
                linkRef, new RecordRef(citationId, null), position, fact ? created : null, fact ? null : created, CreatedTarget: true));
            refs.Add(linkRef);
        }

        return refs;
    }

    private static List<Guid> LinkIds(BatchResult batch, List<string> linkRefs) =>
        linkRefs.Select(linkRef => batch.Results.First(r => r.Ref == linkRef).RecordId).ToList();
}

public sealed record AddedRelative(Guid? RelationshipId, Guid? FactId, Guid PersonId);

public sealed record AddedPersonFact(Guid FactId, IReadOnlyList<Guid> CitationLinkIds);