using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// Saves a whole citation from the browser as one batch: nothing is written unless every part of it is accepted.
public class CitationSaveService(BatchExecutor executor, ConclusionService conclusions, KapwaDbContext db)
{
    public async Task<SavedCitation> CreateAsync(Actor actor, CitationSave save, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (save is null)
        {
            throw new BatchRejectedException("invalid_value", "The citation is required.");
        }

        if (save.Remove is not null)
        {
            throw new BatchRejectedException("invalid_value", "A new citation has nothing to remove.");
        }

        (IReadOnlyList<CitationSaveName> names, IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships) = ItemsOf(save);
        Dictionary<string, RecordRef?> namePeople = CheckNames(names, null);
        CheckFacts(facts, namePeople, null);
        CheckRelationships(relationships, namePeople, null);

        List<BatchOperation> operations = [];
        RecordRef citationReference = await CitationEditService.AddCitationOperationsAsync(db, save.SourceId, save.Source, save.Citation, operations, ct);
        AddNameOperations(names, citationReference, namePeople, null, 0, operations);
        await AddFactOperationsAsync(facts, citationReference, namePeople, 0, operations, ct);
        await AddRelationshipOperationsAsync(relationships, citationReference, namePeople, 0, [], operations, ct);

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        (Guid citationId, Guid sourceId) = await CitationEditService.CreatedCitationAsync(db, batch, ct);
        return new SavedCitation(citationId, sourceId);
    }

    // Saves the changes to an existing citation as one batch. A stored name or line the request does not mention is left as it is;
    // a row goes only when the request lists it under Remove.
    public async Task UpdateAsync(Actor actor, Guid citationId, CitationSave save, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (save is null || save.Citation is null || save.SourceId is not null || save.Source is not null)
        {
            throw new BatchRejectedException("invalid_value", "An existing citation keeps its source; give its locators, not a source.");
        }

        Citation citation = await db.Citations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == citationId, ct)
            ?? throw new BatchRejectedException("record_not_found", "The citation does not exist.");
        (IReadOnlyList<CitationSaveName> names, IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships) = ItemsOf(save);
        StoredCitation stored = await LoadStoredAsync(citationId, ct);
        Dictionary<string, RecordRef?> namePeople = CheckNames(names, stored);
        CheckFacts(facts, namePeople, stored);
        CheckRelationships(relationships, namePeople, stored);
        Removals removals = await CheckRemovalsAsync(citationId, save.Remove, names, facts, relationships, stored, ct);

        List<BatchOperation> operations = [];
        RecordRef citationReference = new(citationId, null);
        NewCitation locators = save.Citation;
        if (citation.Book != locators.Book || citation.Folio != locators.Folio || citation.FolioSide != locators.FolioSide
            || citation.EntryNumber != locators.EntryNumber || citation.Film != locators.Film || citation.ImageNumber != locators.ImageNumber
            || citation.Url != locators.Url || citation.AccessDate != locators.AccessDate || citation.Notes != locators.Notes)
        {
            // The record ID is not edited here: the stored row decides whether the citation has one.
            bool hasExternalId = await db.ExternalIds.AnyAsync(e => e.RecordType == BatchExecutor.CitationRecordType && e.RecordId == citationId, ct);
            operations.Add(new UpdateCitationOperation(
                null, citationReference, locators.Book, locators.Folio, locators.FolioSide, locators.EntryNumber,
                locators.Film, locators.ImageNumber, locators.Url, locators.AccessDate, hasExternalId, locators.Notes));
        }

        int nextName = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
        AddNameOperations(names, citationReference, namePeople, stored, nextName, operations);
        AddStoredLineOperations(facts, relationships, stored, operations);
        int nextFact = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: true, ct);
        int nextRelationship = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: false, ct);
        await AddFactOperationsAsync(facts, citationReference, namePeople, nextFact, operations, ct);
        await AddRelationshipOperationsAsync(relationships, citationReference, namePeople, nextRelationship, removals.Relationships, operations, ct);

        foreach (Guid nameId in removals.NameIds)
        {
            operations.Add(new DeleteRecordOperation(null, BatchExecutor.CitationNameRecordType, new RecordRef(nameId, null)));
        }

        foreach (Guid factId in removals.Facts)
        {
            operations.AddRange(await ConclusionEditService.FactDeleteOperationsAsync(db, factId, ct));
        }

        foreach (Guid relationshipId in removals.Relationships)
        {
            operations.AddRange(await ConclusionEditService.RelationshipDeleteOperationsAsync(db, relationshipId, ct));
        }

        foreach (Guid linkId in removals.LinkIds)
        {
            operations.Add(new DeleteRecordOperation(null, BatchExecutor.CitationLinkRecordType, new RecordRef(linkId, null)));
        }

        if (operations.Count > 0)
        {
            await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);
        }
    }

    // Deletes a citation with its names, citation links, images and record IDs in one batch; its source and the people it names stay.
    // The facts and relationships it cited stay uncited, or go too when only this citation cited them and removeConclusions is set.
    public async Task DeleteAsync(Actor actor, Guid citationId, bool removeConclusions, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new BatchRejectedException("record_not_found", "The citation does not exist.");
        }

        List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToListAsync(ct);
        List<BatchOperation> operations = [];
        HashSet<Guid> covered = [];
        if (removeConclusions)
        {
            foreach (Guid factId in links.Where(l => l.FactId is not null).Select(l => l.FactId!.Value).Distinct())
            {
                if (!await CitedElsewhereAsync(db.CitationLinks.Where(l => l.FactId == factId), citationId, ct))
                {
                    operations.AddRange(await ConclusionEditService.FactDeleteOperationsAsync(db, factId, ct));
                    covered.UnionWith(links.Where(l => l.FactId == factId).Select(l => l.Id));
                }
            }

            foreach (Guid relationshipId in links.Where(l => l.RelationshipId is not null).Select(l => l.RelationshipId!.Value).Distinct())
            {
                if (!await CitedElsewhereAsync(db.CitationLinks.Where(l => l.RelationshipId == relationshipId), citationId, ct))
                {
                    operations.AddRange(await ConclusionEditService.RelationshipDeleteOperationsAsync(db, relationshipId, ct));
                    covered.UnionWith(links.Where(l => l.RelationshipId == relationshipId).Select(l => l.Id));
                }
            }
        }

        foreach ((string recordType, Func<KapwaDbContext, Guid, IQueryable<Guid>> ids) in BatchExecutor.CitationDependents)
        {
            // The links of a fact or relationship removed above go with it.
            AddDeletes(recordType, (await ids(db, citationId).ToListAsync(ct)).Where(id => !covered.Contains(id)));
        }

        AddDeletes(BatchExecutor.CitationRecordType, [citationId]);

        await executor.ExecuteAsync(actor, new BatchRequest(operations, null), ct);

        void AddDeletes(string recordType, IEnumerable<Guid> ids)
        {
            operations.AddRange(ids.Select(id => (BatchOperation)new DeleteRecordOperation(null, recordType, new RecordRef(id, null))));
        }
    }

    private static (IReadOnlyList<CitationSaveName> Names, IReadOnlyList<CitationSaveFact> Facts, IReadOnlyList<CitationSaveRelationship> Relationships) ItemsOf(CitationSave save)
    {
        IReadOnlyList<CitationSaveName> names = save.Names ?? [];
        IReadOnlyList<CitationSaveFact> facts = save.Facts ?? [];
        IReadOnlyList<CitationSaveRelationship> relationships = save.Relationships ?? [];
        if (names.Contains(null!) || facts.Contains(null!) || relationships.Contains(null!))
        {
            throw new BatchRejectedException("invalid_value", "A name, fact or relationship must not be null.");
        }

        return (names, facts, relationships);
    }

    // The live names and citation links of the citation, and the live facts those links cite.
    private async Task<StoredCitation> LoadStoredAsync(Guid citationId, CancellationToken ct)
    {
        Dictionary<Guid, CitationName> names = await db.CitationNames.AsNoTracking().Where(e => e.CitationId == citationId).ToDictionaryAsync(e => e.Id, ct);
        Dictionary<Guid, CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).ToDictionaryAsync(l => l.Id, ct);
        List<Guid> factIds = [.. links.Values.Where(l => l.FactId is not null).Select(l => l.FactId!.Value).Distinct()];
        Dictionary<Guid, Fact> facts = await db.Facts.AsNoTracking().Where(f => factIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);
        return new StoredCitation(names, links, facts);
    }

    // Checks what the request removes against the citation's live rows, and works out what goes: the names, the facts and relationships
    // taken out of the tree with their citations, and the other citation links. A fact or relationship goes only when this citation holds
    // every live citation of it and the request lists every line of this citation that cites it.
    private async Task<Removals> CheckRemovalsAsync(
        Guid citationId,
        CitationSaveRemovals? remove,
        IReadOnlyList<CitationSaveName> names,
        IReadOnlyList<CitationSaveFact> facts,
        IReadOnlyList<CitationSaveRelationship> relationships,
        StoredCitation stored,
        CancellationToken ct)
    {
        IReadOnlyList<Guid> nameIds = remove?.NameIds ?? [];
        IReadOnlyList<Guid> linkIds = remove?.CitationLinkIds ?? [];
        IReadOnlyList<Guid> conclusionLinkIds = remove?.CitationLinkIdsWithConclusion ?? [];
        foreach (Guid nameId in nameIds)
        {
            if (!stored.Names.ContainsKey(nameId))
            {
                throw new BatchRejectedException("record_not_found", "A name to remove is not a name of this citation.");
            }
        }

        foreach (Guid linkId in linkIds.Concat(conclusionLinkIds))
        {
            if (!stored.Links.ContainsKey(linkId))
            {
                throw new BatchRejectedException("record_not_found", "A line to remove is not a line of this citation.");
            }
        }

        List<Guid> allLinkIds = [.. linkIds, .. conclusionLinkIds];
        if (nameIds.Distinct().Count() != nameIds.Count || allLinkIds.Distinct().Count() != allLinkIds.Count)
        {
            throw new BatchRejectedException("invalid_value", "A row is listed for removal more than once.");
        }

        if (names.Any(n => n.Id is { } id && nameIds.Contains(id))
            || facts.Any(f => f.CitationLinkId is { } id && allLinkIds.Contains(id))
            || relationships.Any(r => r.CitationLinkId is { } id && allLinkIds.Contains(id)))
        {
            throw new BatchRejectedException("invalid_value", "A row cannot be both kept in the request and listed for removal.");
        }

        HashSet<Guid> factTargets = [.. conclusionLinkIds.Select(id => stored.Links[id].FactId).OfType<Guid>()];
        HashSet<Guid> relationshipTargets = [.. conclusionLinkIds.Select(id => stored.Links[id].RelationshipId).OfType<Guid>()];
        foreach (Guid factId in factTargets)
        {
            await CheckTargetRemovableAsync(citationId, db.CitationLinks.Where(l => l.FactId == factId), allLinkIds, ct);
        }

        foreach (Guid relationshipId in relationshipTargets)
        {
            await CheckTargetRemovableAsync(citationId, db.CitationLinks.Where(l => l.RelationshipId == relationshipId), allLinkIds, ct);
        }

        if (facts.Any(f => f.FactId is { } id && factTargets.Contains(id)))
        {
            throw new BatchRejectedException("invalid_value", "A new line cannot cite a fact the request removes from the tree.");
        }

        // The links of a removed fact or relationship go with it, so they are not removed on their own.
        List<Guid> aloneIds = [.. linkIds.Where(id => !Covered(stored.Links[id]))];
        return new Removals(nameIds, factTargets, relationshipTargets, aloneIds);

        bool Covered(CitationLink link) =>
            (link.FactId is { } fact && factTargets.Contains(fact)) || (link.RelationshipId is { } relationship && relationshipTargets.Contains(relationship));
    }

    private static async Task CheckTargetRemovableAsync(Guid citationId, IQueryable<CitationLink> targetLinks, IReadOnlyList<Guid> removedLinkIds, CancellationToken ct)
    {
        if (await CitedElsewhereAsync(targetLinks, citationId, ct))
        {
            throw new BatchRejectedException("cited_elsewhere", "Another citation also cites this, so it stays in the tree.");
        }

        if (await targetLinks.AnyAsync(l => !removedLinkIds.Contains(l.Id), ct))
        {
            throw new BatchRejectedException("invalid_value", "Another line of this citation still cites this.");
        }
    }

    // Whether a citation other than this one holds a live citation of the fact or relationship the links cite: such a one stays in the tree.
    private static Task<bool> CitedElsewhereAsync(IQueryable<CitationLink> targetLinks, Guid citationId, CancellationToken ct) =>
        targetLinks.AnyAsync(l => l.CitationId != citationId, ct);

    // A changed quote on a stored line, and a changed value, date or place on the fact a stored fact line cites.
    private static void AddStoredLineOperations(
        IReadOnlyList<CitationSaveFact> facts, IReadOnlyList<CitationSaveRelationship> relationships, StoredCitation stored, List<BatchOperation> operations)
    {
        foreach (CitationSaveFact item in facts.Where(f => f.CitationLinkId is not null))
        {
            CitationLink link = stored.Links[item.CitationLinkId!.Value];
            if (link.Quote != item.Quote)
            {
                operations.Add(new UpdateCitationLinkOperation(null, new RecordRef(link.Id, null), item.Quote, link.Note));
            }

            if (stored.Facts.TryGetValue(link.FactId!.Value, out Fact? fact)
                && (fact.Value != item.Value || fact.DateAsWritten != item.DateAsWritten || fact.Date != item.Date
                    || fact.PlaceAsWritten != item.PlaceAsWritten || fact.PlaceId != item.PlaceId))
            {
                operations.Add(new UpdateFactOperation(
                    null, new RecordRef(fact.Id, null), item.Value, item.DateAsWritten, item.PlaceAsWritten, item.Date,
                    item.PlaceId is { } placeId ? new RecordRef(placeId, null) : null,
                    fact.Notes));
            }
        }

        foreach (CitationSaveRelationship item in relationships.Where(r => r.CitationLinkId is not null))
        {
            CitationLink link = stored.Links[item.CitationLinkId!.Value];
            if (link.Quote != item.Quote)
            {
                operations.Add(new UpdateCitationLinkOperation(null, new RecordRef(link.Id, null), item.Quote, link.Note));
            }
        }
    }

    // Checks each name's shape and returns the person each ref stands for: a stored one by ID, a new one by the ref of its operations, null for a name only.
    private static Dictionary<string, RecordRef?> CheckNames(IReadOnlyList<CitationSaveName> names, StoredCitation? stored)
    {
        Dictionary<string, RecordRef?> people = new(StringComparer.Ordinal);
        HashSet<Guid> seen = [];
        for (int index = 0; index < names.Count; index++)
        {
            CitationSaveName name = names[index];
            if (string.IsNullOrWhiteSpace(name.Ref))
            {
                throw new BatchRejectedException("duplicate_ref", "A name ref must not be blank.");
            }

            BatchExecutor.CheckText(name.Ref, TextLimits.Short);
            if (people.ContainsKey(name.Ref))
            {
                throw new BatchRejectedException("duplicate_ref", $"The name ref {name.Ref} is used more than once.");
            }

            if (name.Id is { } storedId)
            {
                if (stored is null)
                {
                    throw new BatchRejectedException("invalid_value", "A new citation has no stored names.");
                }

                if (!stored.Names.ContainsKey(storedId))
                {
                    throw new BatchRejectedException("record_not_found", $"The name {name.Ref} is not a name of this citation.");
                }

                if (!seen.Add(storedId))
                {
                    throw new BatchRejectedException("invalid_value", "A stored name is given more than once.");
                }
            }

            if (name.PersonId is not null && name.Person is not null)
            {
                throw new BatchRejectedException("invalid_value", $"The name {name.Ref} gives both personId and person; give one or neither.");
            }

            if (name.Id is null && string.IsNullOrWhiteSpace(name.NameAsWritten))
            {
                throw new BatchRejectedException("invalid_value", "Type the name, or clear this row.");
            }

            people[name.Ref] = name.PersonId is { } personId
                ? new RecordRef(personId, null)
                : name.Person is not null ? new RecordRef(null, PersonRef(index)) : null;
        }

        return people;
    }

    private static void CheckFacts(IReadOnlyList<CitationSaveFact> facts, Dictionary<string, RecordRef?> namePeople, StoredCitation? stored)
    {
        HashSet<Guid> seen = [];
        for (int index = 0; index < facts.Count; index++)
        {
            CitationSaveFact fact = facts[index];
            if (fact.CitationLinkId is { } linkId)
            {
                if (stored is null)
                {
                    throw new BatchRejectedException("invalid_value", "A new citation has no stored facts.");
                }

                if (!stored.Links.TryGetValue(linkId, out CitationLink? link) || link.FactId is null)
                {
                    throw new BatchRejectedException("record_not_found", $"Fact {index} is not a fact line of this citation.");
                }

                if (!seen.Add(linkId))
                {
                    throw new BatchRejectedException("invalid_value", "A stored line is given more than once.");
                }

                if (fact.Participants is { Count: > 0 })
                {
                    throw new BatchRejectedException("invalid_value", $"Fact {index} is a stored line, which carries no people.");
                }

                continue;
            }

            if ((fact.Type is null) == (fact.FactId is null))
            {
                throw new BatchRejectedException(
                    "invalid_value", $"Fact {index} must either describe a new fact with a type or cite an existing one by its ID, not both and not neither.");
            }

            if (fact.Type is null)
            {
                continue;
            }

            BatchExecutor.CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
            ParticipantRules.RequireList(fact.Participants, $"Fact {index}");
            foreach (CitationSaveParticipant participant in fact.Participants!)
            {
                PersonOf(participant.Name, namePeople);
                BatchExecutor.CheckMember(participant.Role ?? string.Empty, Vocabulary.Roles, "unknown_role", "The role");
            }

            ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => PersonOf(p.Name, namePeople), fact.Type, $"Fact {index}");
        }
    }

    private static void CheckRelationships(IReadOnlyList<CitationSaveRelationship> relationships, Dictionary<string, RecordRef?> namePeople, StoredCitation? stored)
    {
        HashSet<Guid> seen = [];
        foreach (CitationSaveRelationship relationship in relationships)
        {
            if (relationship.CitationLinkId is { } linkId)
            {
                if (stored is null)
                {
                    throw new BatchRejectedException("invalid_value", "A new citation has no stored relationships.");
                }

                if (!stored.Links.TryGetValue(linkId, out CitationLink? link) || link.RelationshipId is null)
                {
                    throw new BatchRejectedException("record_not_found", "A relationship line is not a relationship line of this citation.");
                }

                if (!seen.Add(linkId))
                {
                    throw new BatchRejectedException("invalid_value", "A stored line is given more than once.");
                }

                continue;
            }

            BatchExecutor.CheckMember(relationship.Kind ?? string.Empty, Vocabulary.RelationshipKinds, "invalid_value", "The relationship kind");
            if (PersonOf(relationship.From, namePeople) == PersonOf(relationship.To, namePeople))
            {
                throw new BatchRejectedException("invalid_participants", "A relationship joins two different people.");
            }
        }
    }

    // The person a name of the request stands for; a ref that is no name of the request, or a name with no person, is refused.
    private static RecordRef PersonOf(string? name, Dictionary<string, RecordRef?> namePeople)
    {
        if (name is null || !namePeople.TryGetValue(name, out RecordRef? person))
        {
            throw new BatchRejectedException("unknown_ref", $"The name {name} is not a name of this citation.");
        }

        return person ?? throw new BatchRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");
    }

    // A stored name is updated when its text differs and its person becomes what the request gives; a new name goes after the highest position.
    private void AddNameOperations(
        IReadOnlyList<CitationSaveName> names, RecordRef citation, Dictionary<string, RecordRef?> namePeople, StoredCitation? stored, int firstPosition, List<BatchOperation> operations)
    {
        int position = firstPosition;
        for (int index = 0; index < names.Count; index++)
        {
            CitationSaveName name = names[index];
            if (name.Person is { } newPerson)
            {
                operations.AddRange(conclusions.PersonOperations(newPerson, PersonRef(index), $"person-name:{index}"));
            }

            if (name.Id is not { } id)
            {
                operations.Add(new CreateCitationNameOperation(null, citation, position++, name.NameAsWritten, name.Description, namePeople[name.Ref]));
                continue;
            }

            CitationName row = stored!.Names[id];
            RecordRef citationName = new(id, null);
            if (row.NameAsWritten != name.NameAsWritten || row.Description != name.Description)
            {
                operations.Add(new UpdateCitationNameOperation(null, citationName, name.NameAsWritten, name.Description));
            }

            if (name.Person is null && name.PersonId == row.PersonId)
            {
                continue;
            }

            if (row.PersonId is not null)
            {
                operations.Add(new UnlinkCitationNameOperation(null, citationName));
            }

            if (namePeople[name.Ref] is { } person)
            {
                operations.Add(new LinkCitationNameOperation(null, citationName, person));
            }
        }
    }

    private async Task AddFactOperationsAsync(
        IReadOnlyList<CitationSaveFact> facts, RecordRef citation, Dictionary<string, RecordRef?> namePeople, int firstPosition, List<BatchOperation> operations, CancellationToken ct)
    {
        Dictionary<(RecordRef Person, string Type), int> highestOrder = [];
        int position = firstPosition;
        for (int index = 0; index < facts.Count; index++)
        {
            CitationSaveFact fact = facts[index];
            if (fact.CitationLinkId is not null)
            {
                continue;
            }

            RecordRef target;
            bool created = fact.Type is not null;
            if (fact.Type is { } type)
            {
                List<RecordRef> people = fact.Participants!.Select(p => PersonOf(p.Name, namePeople)).ToList();
                int order = await EvidenceService.NextOrderAsync(db, people[0], type, highestOrder, ct);
                highestOrder[(people[0], type)] = order;
                target = new RecordRef(null, $"fact:{index}");
                operations.Add(new CreateFactOperation(
                    target.Ref, type, fact.Value, fact.DateAsWritten, fact.PlaceAsWritten, fact.Date,
                    fact.PlaceId is { } placeId ? new RecordRef(placeId, null) : null, order));
                for (int participant = 0; participant < fact.Participants!.Count; participant++)
                {
                    operations.Add(new CreateFactParticipantOperation(null, target, people[participant], fact.Participants[participant].Role, null));
                }
            }
            else
            {
                target = new RecordRef(fact.FactId, null);
            }

            operations.Add(new CreateCitationLinkOperation(null, citation, position++, target, null, fact.Quote, null, created));
        }
    }

    private async Task AddRelationshipOperationsAsync(
        IReadOnlyList<CitationSaveRelationship> relationships, RecordRef citation, Dictionary<string, RecordRef?> namePeople, int firstPosition, HashSet<Guid> removedRelationships, List<BatchOperation> operations, CancellationToken ct)
    {
        List<(string Kind, RecordRef From, RecordRef To, RecordRef Target)> made = [];
        int position = firstPosition;
        for (int index = 0; index < relationships.Count; index++)
        {
            CitationSaveRelationship item = relationships[index];
            if (item.CitationLinkId is not null)
            {
                continue;
            }

            string kind = item.Kind!;
            RecordRef from = PersonOf(item.From, namePeople);
            RecordRef to = PersonOf(item.To, namePeople);
            RecordRef? target = made
                .Where(r => r.Kind == kind && EvidenceService.SamePair(kind, r.From, r.To, from, to))
                .Select(r => (RecordRef?)r.Target)
                .FirstOrDefault();
            target ??= await EvidenceService.ExistingRelationshipAsync(db, kind, from, to, ct);
            if (target is { Id: { } existingId } && removedRelationships.Contains(existingId))
            {
                // The request takes this relationship out of the tree, so a new line makes its own.
                target = null;
            }

            bool created = target is null;
            if (created)
            {
                target = new RecordRef(null, $"relationship:{index}");
                operations.Add(new CreateRelationshipOperation(
                    target.Value.Ref, kind, from, to,
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType(kind),
                    Vocabulary.DefaultRelationshipStatus(kind)));
                made.Add((kind, from, to, target.Value));
            }

            operations.Add(new CreateCitationLinkOperation(null, citation, position++, null, target, item.Quote, null, created));
        }
    }

    private static string PersonRef(int index) => $"person:{index}";

    // The live rows of a citation a save can name.
    private sealed record StoredCitation(Dictionary<Guid, CitationName> Names, Dictionary<Guid, CitationLink> Links, Dictionary<Guid, Fact> Facts);

    // What a save removes: names, facts and relationships taken out of the tree, and citation links removed on their own.
    private sealed record Removals(IReadOnlyList<Guid> NameIds, HashSet<Guid> Facts, HashSet<Guid> Relationships, IReadOnlyList<Guid> LinkIds);
}
