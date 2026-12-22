using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PersonEditService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Writes one person that cites no citation, with their notes, their first name and the parts of that name, and the
    // external ID when one is given, refused with external_id_exists when the tree already holds it.
    public async Task<CreatePersonResult> CreateAsync(Actor actor, NewPerson person, CancellationToken ct, NewExternalId? externalId = null)
    {
        if (person is null)
        {
            throw new WriteRejectedException("invalid_value", "A person is required.");
        }

        (Guid? batchId, (Guid personId, Guid nameId)) = await writer.RunAsync(
            actor,
            async ct =>
            {
                (Guid personId, Guid nameId) made = await AddPersonAsync(writes, person, ct);
                if (externalId is not null)
                {
                    await writes.CreateExternalIdAsync(made.personId, externalId.System, externalId.Value, ct);
                }

                return made;
            },
            ct);
        return new CreatePersonResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), personId, nameId);
    }

    // The person that carries the external ID, or null when nothing carries it.
    internal static async Task<Guid?> FindByExternalIdAsync(KapwaDbContext db, NewExternalId externalId, CancellationToken ct) =>
        (await ReadQueries.ExternalIdAsync(db, externalId, ct))?.PersonId;

    // Gives the person one more external ID, refused with external_id_exists when the tree already holds it.
    public async Task<CreateExternalIdResult> AddExternalIdAsync(Actor actor, Guid personId, NewExternalId externalId, CancellationToken ct)
    {
        NewExternalId given = externalId ?? throw new WriteRejectedException("invalid_value", "An external ID is required.");
        (Guid? batchId, Guid externalIdId) = await writer.RunAsync(
            actor, ct => writes.CreateExternalIdAsync(personId, given.System, given.Value, ct), ct);
        return new CreateExternalIdResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), externalIdId);
    }

    // Gives an external ID a new system and value, refused with external_id_exists when another holds them.
    public async Task<UpdateResult> UpdateExternalIdAsync(Actor actor, Guid externalIdId, NewExternalId externalId, CancellationToken ct)
    {
        NewExternalId given = externalId ?? throw new WriteRejectedException("invalid_value", "An external ID is required.");
        Guid? batchId = await writer.RunAsync(
            actor, ct => writes.UpdateExternalIdAsync(externalIdId, given.System, given.Value, ct), ct);
        return new UpdateResult(batchId, externalIdId);
    }

    public async Task<DeleteResult> DeleteExternalIdAsync(Actor actor, Guid externalIdId, CancellationToken ct) =>
        new(await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.ExternalId, externalIdId, ct), ct));

    // Changes the person's sex and notes and their names in one run; every value the patch leaves out keeps what is stored. The
    // person's own values come first, then the names changed, the names removed, the names put in order, and last the names added.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid personId, PersonPatch patch, CancellationToken ct)
    {
        if (patch is null)
        {
            throw new WriteRejectedException("invalid_value", "The change is required.");
        }

        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["notes"]);
        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Person stored = await db.Persons.AsNoTracking().SingleOrDefaultAsync(p => p.Id == personId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The person does not exist.");
                Dictionary<Guid, PersonName> names = await db.PersonNames.AsNoTracking().Where(n => n.PersonId == personId).ToDictionaryAsync(n => n.Id, ct);
                List<(PersonNameChange Change, HashSet<string> Cleared)> changes = CheckedNameChanges(patch.ChangeNames, patch.RemoveNameIds, names);
                if (patch.AddNames?.Contains(null!) == true)
                {
                    throw new WriteRejectedException("invalid_value", "A name to add must not be null.");
                }

                await CheckExternalIdChangesAsync(personId, patch, ct);

                if (patch.Sex is not null || patch.Notes is not null || clear.Count > 0)
                {
                    await writes.UpdatePersonAsync(
                        personId, patch.Sex ?? stored.Sex, PatchValues.Overlay("notes", patch.Notes, stored.Notes, clear), ct);
                }

                foreach ((PersonNameChange change, HashSet<string> cleared) in changes)
                {
                    PersonName name = names[change.Id];
                    IReadOnlyList<NewNamePart> parts = cleared.Contains("nameParts")
                        ? []
                        : change.NameParts is not null
                            ? change.NameParts
                            : (await db.NameParts.AsNoTracking().Where(p => p.PersonNameId == change.Id).OrderBy(p => p.Position).ToListAsync(ct))
                                .Select(p => new NewNamePart(p.Type, p.Value)).ToList();
                    await UpdateNameAsync(actor, change.Id, new NewPersonName(change.NameAsWritten ?? name.NameAsWritten, parts, PatchValues.Overlay("type", change.Type, name.Type, cleared)), ct);
                }

                foreach (Guid nameId in patch.RemoveNameIds ?? [])
                {
                    await DeleteNameAsync(actor, nameId, ct);
                }

                if (patch.NameOrder is not null)
                {
                    await OrderNamesAsync(actor, personId, patch.NameOrder, ct);
                }

                foreach (NewPersonName added in patch.AddNames ?? [])
                {
                    await AddNameAsync(actor, personId, added, ct);
                }

                // Removed first, so a value one external ID gives up can be taken by another in the same call.
                foreach (Guid externalIdId in patch.RemoveExternalIdIds ?? [])
                {
                    await DeleteExternalIdAsync(actor, externalIdId, ct);
                }

                foreach (ExternalIdChange change in patch.ChangeExternalIds ?? [])
                {
                    await UpdateExternalIdAsync(actor, change.Id, new NewExternalId(change.System, change.Value), ct);
                }

                foreach (NewExternalId added in patch.AddExternalIds ?? [])
                {
                    await AddExternalIdAsync(actor, personId, added, ct);
                }
            },
            ct);
        return new UpdateResult(batchId, personId);
    }

    // A null item, or an ID listed twice or both changed and removed, is invalid_value, and one that is not this person's is record_not_found.
    private async Task CheckExternalIdChangesAsync(Guid personId, PersonPatch patch, CancellationToken ct)
    {
        if (patch.AddExternalIds?.Contains(null!) == true || patch.ChangeExternalIds?.Contains(null!) == true)
        {
            throw new WriteRejectedException("invalid_value", "An external ID to add or change must not be null.");
        }

        HashSet<Guid> stored = [.. await db.ExternalIds.AsNoTracking().Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct)];
        PatchValues.CheckIds([.. (patch.ChangeExternalIds ?? []).Select(c => c.Id)], patch.RemoveExternalIdIds ?? [], stored.Contains, "external ID", "person");
    }

    // The name changes, each with the values it empties; a null item, an ID listed twice or also removed, or a value both
    // given and cleared is invalid_value, and a name changed or removed that is not one of the person's names is record_not_found.
    private static List<(PersonNameChange Change, HashSet<string> Cleared)> CheckedNameChanges(
        IReadOnlyList<PersonNameChange>? changes, IReadOnlyList<Guid>? removed, Dictionary<Guid, PersonName> names)
    {
        changes ??= [];
        if (changes.Contains(null!))
        {
            throw new WriteRejectedException("invalid_value", "A name to change must not be null.");
        }

        PatchValues.CheckIds([.. changes.Select(c => c.Id)], removed ?? [], names.ContainsKey, "name", "person");
        List<(PersonNameChange, HashSet<string>)> checkedChanges = [];
        foreach (PersonNameChange change in changes)
        {
            HashSet<string> cleared = PatchValues.Cleared(change.Clear, ["nameParts", "type"]);
            if (cleared.Contains("nameParts") && change.NameParts is not null)
            {
                throw new WriteRejectedException("invalid_value", "nameParts is both given and listed in clear.");
            }

            checkedChanges.Add((change, cleared));
        }

        return checkedChanges;
    }

    public async Task UpdateAsync(Actor actor, Guid personId, string sex, string? notes, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.UpdatePersonAsync(personId, sex, notes, ct), ct);

    public async Task<Guid> AddNameAsync(Actor actor, Guid personId, NewPersonName name, CancellationToken ct)
    {
        IReadOnlyList<NewNamePart> parts = CheckedParts(name.NameParts);
        (_, Guid nameId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                int order = (await db.PersonNames.Where(n => n.PersonId == personId).Select(n => (int?)n.Order).MaxAsync(ct)) + 1 ?? 0;
                string? sortKey = SortKey(parts);
                Guid nameId = await writes.CreatePersonNameAsync(personId, name.NameAsWritten, order, sortKey, name.Type, ct);
                await AddPartsAsync(writes, parts, nameId, ct);
                return nameId;
            },
            ct);
        return nameId;
    }

    public async Task UpdateNameAsync(Actor actor, Guid nameId, NewPersonName name, CancellationToken ct)
    {
        IReadOnlyList<NewNamePart> parts = CheckedParts(name.NameParts);
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The name does not exist.");
                List<NamePart> old = await db.NameParts.Where(p => p.PersonNameId == nameId).OrderBy(p => p.Position).ToListAsync(ct);

                string? sortKey = SortKey(parts);
                await writes.UpdatePersonNameAsync(nameId, name.NameAsWritten, stored.Order, sortKey, name.Type, ct);
                bool same = old.Count == parts.Count
                    && old.Select((p, i) => p.Type == parts[i].Type && p.Value == parts[i].Value).All(x => x);
                if (!same)
                {
                    foreach (NamePart part in old)
                    {
                        await writes.DeleteAsync(RecordTypes.NamePart, part.Id, ct);
                    }

                    await AddPartsAsync(writes, parts, nameId, ct);
                }
            },
            ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid nameId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PersonName stored = await db.PersonNames.FirstOrDefaultAsync(n => n.Id == nameId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The name does not exist.");
                await DeleteNameRecordsAsync(nameId, ct);
            },
            ct);
    }

    public async Task DeleteAsync(Actor actor, Guid personId, CancellationToken ct)
    {
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                foreach (Guid citationNameId in await db.CitationNames.Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct))
                {
                    await writes.UnlinkCitationNameAsync(citationNameId, ct);
                }

                List<Guid> factIds = await db.FactParticipants.Where(p => p.PersonId == personId).Select(p => p.FactId).Distinct().ToListAsync(ct);
                foreach (Guid factId in factIds)
                {
                    await FactService.DeleteFactRecordsAsync(writes, db, factId, ct);
                }

                foreach (Guid relationshipId in await db.Relationships.Where(r => r.FromPersonId == personId || r.ToPersonId == personId).Select(r => r.Id).ToListAsync(ct))
                {
                    await RelationshipService.DeleteRelationshipRecordsAsync(writes, db, relationshipId, ct);
                }

                foreach (Guid associationId in await db.Associations.Where(a => a.FromPersonId == personId || a.ToPersonId == personId).Select(a => a.Id).ToListAsync(ct))
                {
                    await AssociationService.DeleteAssociationRecordsAsync(writes, db, associationId, ct);
                }

                foreach (Guid externalIdId in await db.ExternalIds.Where(e => e.PersonId == personId).Select(e => e.Id).ToListAsync(ct))
                {
                    await writes.DeleteAsync(RecordTypes.ExternalId, externalIdId, ct);
                }

                foreach (Guid nameId in await db.PersonNames.Where(n => n.PersonId == personId).Select(n => n.Id).ToListAsync(ct))
                {
                    await DeleteNameRecordsAsync(nameId, ct);
                }

                await writes.DeleteAsync(RecordTypes.Person, personId, ct);
            },
            ct);
    }

    // A fact about one person, in the role its type gives them, cited in the same batch by each existing citation given.
    public async Task<AddedPersonFact> AddFactAsync(Actor actor, Guid personId, NewPersonFact fact, CancellationToken ct)
    {
        if (fact is null)
        {
            throw new WriteRejectedException("invalid_value", "The fact is missing.");
        }

        (_, AddedPersonFact added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                TreeWrites.CheckMember(fact.Type, Vocabulary.FactTypes, "unknown_type", "The fact type");
                FactTypeDefinition definition = Vocabulary.FactTypeDefinitionOf(fact.Type)!;
                string withArticle = Vocabulary.FactTypeWithArticle(fact.Type);
                string named = $"{char.ToUpperInvariant(withArticle[0])}{withArticle[1..]} fact";
                List<NewFactParticipant> participants = [new NewFactParticipant(personId, definition.Role)];
                if (definition.People == Vocabulary.Pair)
                {
                    if (fact.OtherPersonId is not { } otherId)
                    {
                        throw new WriteRejectedException("invalid_value", $"{named} is about a couple: give the other person.");
                    }

                    if (otherId == personId)
                    {
                        throw new WriteRejectedException("invalid_participants", $"{named} needs two different people.");
                    }

                    if (!await db.Persons.AnyAsync(p => p.Id == otherId, ct))
                    {
                        throw new WriteRejectedException("record_not_found", "The other person does not exist.");
                    }

                    participants.Add(new NewFactParticipant(otherId, definition.Role));
                }
                else if (fact.OtherPersonId is not null)
                {
                    throw new WriteRejectedException("invalid_value", $"{named} is about one person, so it takes no other person.");
                }

                int order = await EvidenceService.NextOrderAsync(db, personId, fact.Type, [], ct);
                Guid factId = await FactService.AddFactAsync(
                    writes, new NewFact(fact.Type, participants, fact.Value, fact.Date, fact.PlaceId, null, fact.Notes), order, ct);
                List<Guid> linkIds = await CiteAsync(fact.Citations, factId, LinkTarget.Fact, ct);
                return new AddedPersonFact(factId, linkIds);
            },
            ct);
        return added;
    }

    public async Task<AddedRelative> AddRelativeAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        (_, AddedRelative added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (relative.Relation is not (Vocabulary.Parent or Vocabulary.Spouse or Vocabulary.Child))
                {
                    throw new WriteRejectedException("invalid_value", "The relation must be parent, spouse or child.");
                }

                if ((relative.PersonId is null) == (relative.Person is null))
                {
                    throw new WriteRejectedException("invalid_value", "Give either an existing person or a new person, not both and not neither.");
                }

                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                if (relative.PersonId is { } existingId && !await db.Persons.AnyAsync(p => p.Id == existingId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The relative does not exist.");
                }

                if (relative.FactType is not null && relative.Relation != Vocabulary.Spouse)
                {
                    throw new WriteRejectedException("invalid_value", "Only a spouse or partner is added with a fact type.");
                }

                return relative.Relation == Vocabulary.Spouse
                    ? await AddSpouseAsync(actor, personId, relative, ct)
                    : await AddParentOrChildAsync(actor, personId, relative, ct);
            },
            ct);
        return added;
    }

    // A spouse or partner is added as an undated marriage or partnership fact that cites nothing, with the two people in its type's
    // role and the notes given. A pair already holding a fact that begins a couple is already related.
    private async Task<AddedRelative> AddSpouseAsync(Actor actor, Guid personId, NewRelative relative, CancellationToken ct)
    {
        string type = relative.FactType ?? Vocabulary.Marriage;
        if (type is not (Vocabulary.Marriage or Vocabulary.Partnership))
        {
            throw new WriteRejectedException("invalid_value", "A spouse or partner is added with a marriage or a partnership.");
        }

        FactTypeDefinition definition = Vocabulary.FactTypeDefinitionOf(type)!;
        string label = type == Vocabulary.Marriage ? "A marriage" : "A partnership";
        if (relative.RelationshipType is not null || relative.Status is not null)
        {
            throw new WriteRejectedException("invalid_value", $"{label} has no relationship type or status.");
        }

        if (relative.Citations is { Count: > 0 })
        {
            throw new WriteRejectedException("invalid_value", $"{label} added here cites nothing; cite it from the citation's page.");
        }

        if (relative.PersonId is { } existingId)
        {
            if (existingId == personId)
            {
                throw new WriteRejectedException("invalid_participants", $"{label} needs two different people.");
            }

            string[] beginning = [.. Vocabulary.FactTypeDefinitions.Where(d => d.Couple == Vocabulary.CoupleBegins).Select(d => d.Type)];
            if (await db.Facts.AnyAsync(f => beginning.Contains(f.Type)
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == personId)
                && db.FactParticipants.Any(p => p.FactId == f.Id && p.PersonId == existingId), ct))
            {
                throw AlreadyRelated();
            }
        }

        (_, AddedRelative added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                int order = await EvidenceService.NextOrderAsync(db, personId, type, [], ct);
                Guid otherId = await WriteRelativeAsync(relative, ct);
                Guid factId = await FactService.AddFactAsync(
                    writes, type, null, null, null, order, relative.Notes,
                    [(personId, definition.Role, null), (otherId, definition.Role, null)], ct);
                return new AddedRelative(null, factId, otherId);
            },
            ct);
        return added;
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

        (_, AddedRelative added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid otherId = await WriteRelativeAsync(relative, ct);
                (Guid fromId, Guid toId) = isParent ? (otherId, personId) : (personId, otherId);
                Guid relationshipId = await writes.CreateRelationshipAsync(
                    fromId,
                    toId,
                    relative.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    relative.Status,
                    0,
                    relative.Notes,
                    ct);

                await CiteAsync(relative.Citations, relationshipId, LinkTarget.Relationship, ct);
                return new AddedRelative(relationshipId, null, otherId);
            },
            ct);
        return added;
    }

    // The relative's ID: a person already in the tree, or one this write creates.
    private async Task<Guid> WriteRelativeAsync(NewRelative relative, CancellationToken ct) =>
        relative.Person is { } person
            ? (await AddPersonAsync(writes, person, ct)).PersonId
            : relative.PersonId!.Value;

    private static WriteRejectedException AlreadyRelated() =>
        new("relationship_exists", "That person already has this relationship with them.");

    public async Task OrderNamesAsync(Actor actor, Guid personId, IReadOnlyList<Guid> nameIds, CancellationToken ct)
    {
        if (nameIds is null)
        {
            throw new WriteRejectedException("invalid_value", "The order must list the person's names.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                Dictionary<Guid, PersonName> names = await db.PersonNames.Where(n => n.PersonId == personId).ToDictionaryAsync(n => n.Id, ct);
                List<(Guid Id, int Order)> moved = MovedPositions(nameIds, names.Values.Select(n => (n.Id, n.Order)).ToList())
                    ?? throw new WriteRejectedException("invalid_value", "The order must list each of the person's names exactly once.");

                foreach ((Guid id, int order) in moved)
                {
                    PersonName stored = names[id];
                    await writes.UpdatePersonNameAsync(id, stored.NameAsWritten, order, stored.SortKey, stored.Type, ct);
                }
            },
            ct);
    }

    public async Task OrderFactsAsync(Actor actor, Guid personId, IReadOnlyList<Guid> factIds, CancellationToken ct)
    {
        if (factIds is null || factIds.Count == 0)
        {
            throw new WriteRejectedException("invalid_value", "The order must list the person's facts of one type.");
        }

        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The person does not exist.");
                }

                List<Fact> facts = await ReadQueries.OwnFactParticipants(db, [personId])
                    .Join(db.Facts.AsNoTracking(), p => p.FactId, f => f.Id, (p, f) => f)
                    .Distinct()
                    .ToListAsync(ct);
                string? type = facts.FirstOrDefault(f => f.Id == factIds[0])?.Type;
                List<(Guid Id, int Order)> moved = MovedPositions(factIds, facts.Where(f => f.Type == type).Select(f => (f.Id, f.Order)).ToList())
                    ?? throw new WriteRejectedException("invalid_value", "The order must list each of the person's facts of one type exactly once.");

                foreach ((Guid id, int order) in moved)
                {
                    await writes.UpdateFactOrderAsync(id, order, ct);
                }
            },
            ct);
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

    // Cites the fact or relationship the write has just created by each existing citation given, once each, after that
    // citation's last link of its kind; answers the IDs of the links, in the order the citations were given.
    private async Task<List<Guid>> CiteAsync(IReadOnlyList<ExistingCitation>? citations, Guid targetId, LinkTarget target, CancellationToken ct) =>
        citations is null
            ? []
            : await CitingLinks.AddLinksAsync(db, writes, CitingLinks.CitationIds(citations), targetId, target, createdTarget: true, ct);

    // Deletes a name and its parts, the parts first.
    private async Task DeleteNameRecordsAsync(Guid nameId, CancellationToken ct)
    {
        foreach (Guid partId in await db.NameParts.Where(p => p.PersonNameId == nameId).Select(p => p.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.NamePart, partId, ct);
        }

        await writes.DeleteAsync(RecordTypes.PersonName, nameId, ct);
    }

    // Writes a person, with their notes, their first name and the parts of that name, and answers the IDs of the person and the name.
    internal static async Task<(Guid PersonId, Guid NameId)> AddPersonAsync(TreeWrites writes, NewPerson person, CancellationToken ct)
    {
        string sex = person.Sex ?? Vocabulary.Unknown;
        IReadOnlyList<NewNamePart> parts = CheckedParts(person.NameParts);
        string? sortKey = SortKey(parts);
        Guid personId = await writes.CreatePersonAsync(sex, person.Notes, ct);
        Guid nameId = await writes.CreatePersonNameAsync(personId, person.NameAsWritten, 0, sortKey, null, ct);
        await AddPartsAsync(writes, parts, nameId, ct);
        return (personId, nameId);
    }

    // The parts a name was given, none when it was given no list; a list holding a null is refused.
    internal static IReadOnlyList<NewNamePart> CheckedParts(IReadOnlyList<NewNamePart>? parts)
    {
        if (parts?.Contains(null!) == true)
        {
            throw new WriteRejectedException("invalid_value", "A name part must not be null.");
        }

        return parts ?? [];
    }

    // Writes a name's parts, in the order given.
    internal static async Task AddPartsAsync(TreeWrites writes, IReadOnlyList<NewNamePart> parts, Guid nameId, CancellationToken ct)
    {
        for (int position = 0; position < parts.Count; position++)
        {
            await writes.CreateNamePartAsync(nameId, position, parts[position].Type, parts[position].Value, ct);
        }
    }

    // The surname parts in the order given, then a comma, then the given and middle parts. A name with only one of the
    // two sides is that side alone, with no comma; null when no part contributes.
    internal static string? SortKey(IReadOnlyList<NewNamePart> parts) => SortKey(parts.Select(p => (p.Type, p.Value)).ToList());

    internal static string? SortKey(IReadOnlyList<(string Type, string Value)> parts)
    {
        string surnames = string.Join(' ', parts.Where(p => Vocabulary.SurnamePartTypes.Contains(p.Type)).Select(p => p.Value));
        string givens = string.Join(' ', parts.Where(p => Vocabulary.GivenPartTypes.Contains(p.Type)).Select(p => p.Value));
        if (surnames.Length == 0 && givens.Length == 0)
        {
            return null;
        }

        return TextNormalizer.Normalize(surnames.Length == 0 || givens.Length == 0 ? surnames + givens : $"{surnames}, {givens}");
    }
}

public sealed record NewPerson(string NameAsWritten, string? Sex = null, IReadOnlyList<NewNamePart>? NameParts = null, string? Notes = null);

public sealed record NewNamePart(string Type, string Value);

public sealed record NewPersonName(string NameAsWritten, IReadOnlyList<NewNamePart>? NameParts = null, string? Type = null);

// FactType is for a spouse only: the fact that records the couple, marriage (the default) or partnership.
public sealed record NewRelative(string Relation, Guid? PersonId = null, NewPerson? Person = null, string? RelationshipType = null, string? Status = null, IReadOnlyList<ExistingCitation>? Citations = null, string? Notes = null, string? FactType = null);

// OtherPersonId is for a pair type only: the couple's other person, who takes the type's role beside the person.
public sealed record NewPersonFact(string Type, string? Value = null, string? Date = null, Guid? PlaceId = null, string? Notes = null, IReadOnlyList<ExistingCitation>? Citations = null, Guid? OtherPersonId = null);

public sealed record AddedRelative(Guid? RelationshipId, Guid? FactId, Guid PersonId);

public sealed record AddedPersonFact(Guid FactId, IReadOnlyList<Guid> CitationLinkIds);

// The changes one call makes to a person: their own values, their names added, changed, removed and reordered, and their external IDs
// added, changed and removed. Clear takes notes.
public sealed record PersonPatch(
    string? Sex = null,
    string? Notes = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<NewPersonName>? AddNames = null,
    IReadOnlyList<PersonNameChange>? ChangeNames = null,
    IReadOnlyList<Guid>? RemoveNameIds = null,
    IReadOnlyList<Guid>? NameOrder = null,
    IReadOnlyList<NewExternalId>? AddExternalIds = null,
    IReadOnlyList<ExternalIdChange>? ChangeExternalIds = null,
    IReadOnlyList<Guid>? RemoveExternalIdIds = null);

// A stored external ID, by its ID, with the system and value that replace it.
public sealed record ExternalIdChange(Guid Id, string System, string Value);

// A stored name, by its ID, with the values to change; Clear takes nameParts and type.
public sealed record PersonNameChange(Guid Id, string? NameAsWritten = null, IReadOnlyList<NewNamePart>? NameParts = null, IReadOnlyList<string>? Clear = null, string? Type = null);
