using System.Text.Json;
using System.Text.Json.Nodes;

using Kapwa.Core.Batches;
using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class EvidenceService(BatchExecutor executor, KapwaDbContext db, TreeService trees, ConclusionService conclusions)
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

        if (bundle.Citation is null)
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle needs a citation.");
        }

        if (bundle.Names is not null)
        {
            ValidateNames(bundle);
        }
        else
        {
            ValidateRecordPersons(bundle);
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

    private static void ValidateRecordPersons(SourceBundle bundle)
    {
        if (bundle.RecordPersons is null || bundle.Claims is null || bundle.RecordPersons.Contains(null!) || bundle.Claims.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle gives either names, or a list of record-persons and a list of claims, none of them null.");
        }

        if (bundle.Facts is not null || bundle.Relationships is not null)
        {
            throw new BatchRejectedException("invalid_bundle", "Facts and relationships are given with names.");
        }

        foreach (NewRecordPerson recordPerson in bundle.RecordPersons)
        {
            CheckRefText(recordPerson.Ref, "record-person");
        }

        HashSet<string> refs = new(StringComparer.Ordinal);
        foreach (NewRecordPerson recordPerson in bundle.RecordPersons)
        {
            AddRef(refs, recordPerson.Ref, "record-person");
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
    }

    private static void ValidateNames(SourceBundle bundle)
    {
        if (bundle.RecordPersons is { Count: > 0 } || bundle.Claims is { Count: > 0 })
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle gives either names, or record-persons and claims, not both.");
        }

        if (bundle.Names!.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A name must not be null.");
        }

        HashSet<string> refs = new(StringComparer.Ordinal);
        foreach (NewEntryName name in bundle.Names!)
        {
            CheckRefText(name.Ref, "name");
            AddRef(refs, name.Ref, "name");

            if (name.PersonId is not null && name.Person is not null)
            {
                throw new BatchRejectedException("invalid_name", $"The name {name.Ref} gives both personId and person; give one or neither.");
            }

            if (name.Person?.ExternalId is { } externalId)
            {
                BatchExecutor.CheckExternalId(externalId.System, externalId.Value);
            }
        }

        ValidateFacts(bundle.Facts, refs);
        ValidateRelationships(bundle.Relationships, refs);
    }

    // The shape of each fact item, before anything is looked up: which of the two forms it is, and that every ref it uses points somewhere.
    private static void ValidateFacts(IReadOnlyList<NewEntryFact>? facts, HashSet<string> nameRefs)
    {
        if (facts is null)
        {
            return;
        }

        if (facts.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A fact must not be null.");
        }

        HashSet<string> factRefs = new(StringComparer.Ordinal);
        for (int index = 0; index < facts.Count; index++)
        {
            NewEntryFact fact = facts[index];
            if (fact.Ref is not null)
            {
                CheckRefText(fact.Ref, "fact");
            }

            bool pointing = fact.FactId is not null || fact.SameAs is not null;
            bool described = fact.Type is not null || fact.Participants is not null;
            if (pointing == described || (fact.FactId is not null && fact.SameAs is not null))
            {
                throw new BatchRejectedException(
                    "invalid_fact",
                    $"Fact {index} must either describe a new fact with a type and participants, or point at an existing one with exactly one of factId and sameAs.");
            }

            if (fact.SameAs is not null && !factRefs.Contains(fact.SameAs))
            {
                throw new BatchRejectedException("unknown_ref", $"Fact {index} points at {fact.SameAs}, which is not the ref of an earlier fact.");
            }

            if (described)
            {
                ValidateNewFact(fact, index, nameRefs);
            }

            // Added last, so a fact cannot point at itself with sameAs.
            if (fact.Ref is not null)
            {
                AddRef(factRefs, fact.Ref, "fact");
            }
        }
    }

    private static void CheckRefText(string? reference, string label)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            throw new BatchRejectedException("invalid_text", $"A {label} ref must not be blank.");
        }

        BatchExecutor.CheckText(reference, TextLimits.Short);
    }

    private static void AddRef(HashSet<string> seen, string reference, string label)
    {
        if (!seen.Add(reference))
        {
            throw new BatchRejectedException("duplicate_ref", $"The {label} ref {reference} is used more than once.");
        }
    }

    private static void ValidateNewFact(NewEntryFact fact, int index, HashSet<string> nameRefs)
    {
        BatchExecutor.CheckMember(fact.Type ?? string.Empty, Vocabulary.FactTypes, "unknown_type", "The fact type");
        ParticipantRules.RequireList(fact.Participants, $"Fact {index}");
        foreach (NewEntryFactParticipant participant in fact.Participants!)
        {
            if (participant.Name is null || !nameRefs.Contains(participant.Name))
            {
                throw new BatchRejectedException("unknown_ref", $"The name {participant.Name} in fact {index} is not a name of the bundle.");
            }

            BatchExecutor.CheckMember(participant.Role ?? string.Empty, Vocabulary.Roles, "unknown_role", "The role");
        }

        // Everyone a bundle puts on a fact is someone the fact is about.
        ParticipantRules.RequirePrincipals(fact.Participants, _ => true, p => p.Role, p => p.Name, fact.Type!, $"Fact {index}");
    }

    private static void ValidateRelationships(IReadOnlyList<NewEntryRelationship>? relationships, HashSet<string> nameRefs)
    {
        if (relationships is null)
        {
            return;
        }

        if (relationships.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A relationship must not be null.");
        }

        foreach (NewEntryRelationship relationship in relationships)
        {
            BatchExecutor.CheckMember(relationship.Kind ?? string.Empty, Vocabulary.RelationshipKinds, "invalid_value", "The relationship kind");
            foreach (string? name in new[] { relationship.From, relationship.To })
            {
                if (name is null || !nameRefs.Contains(name))
                {
                    throw new BatchRejectedException("unknown_ref", $"The name {name} in a relationship is not a name of the bundle.");
                }
            }
        }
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
            citation.ExternalId is not null, citation.Notes));

        RecordRef citationReference = new(null, CitationRef);
        if (citation.ExternalId is { } externalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        if (bundle.Names is not null)
        {
            Dictionary<string, RecordRef?> people = await AddNameOperationsAsync(bundle.Names, citationReference, operations, new Dictionary<int, EntryName>(), ct);
            await AddFactAndRelationshipOperationsAsync(bundle, citationReference, people, operations, new Dictionary<int, CitationLink>(), new Dictionary<int, CitationLink>(), ct);
            return operations;
        }

        Dictionary<string, RecordRef> recordPersons = [];
        for (int index = 0; index < bundle.RecordPersons!.Count; index++)
        {
            NewRecordPerson recordPerson = bundle.RecordPersons[index];
            operations.Add(new CreateRecordPersonOperation(RecordPersonRef(recordPerson.Ref), citationReference, index, recordPerson.NameAsWritten));
            recordPersons[recordPerson.Ref] = new RecordRef(null, RecordPersonRef(recordPerson.Ref));
        }

        for (int index = 0; index < bundle.Claims!.Count; index++)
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
            || !FieldsEqual(found.Fields, citation.Fields) || found.Notes != citation.Notes;
        if (citationDiffers)
        {
            operations.Add(new UpdateCitationOperation(
                null, citationReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
                citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate, citation.TemplateKey, citation.Fields?.GetRawText(),
                hasExternalId || citation.ExternalId is not null, citation.Notes));
        }

        if (citation.ExternalId is { } externalId && !hasExternalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        if (bundle.Names is not null)
        {
            (Dictionary<int, EntryName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredEntryRowsAsync(found.Id, ct);
            Dictionary<string, RecordRef?> people = await AddNameOperationsAsync(bundle.Names, citationReference, operations, nameRows, ct);
            await AddFactAndRelationshipOperationsAsync(bundle, citationReference, people, operations, factLinks, relationshipLinks, ct);
            return operations;
        }

        Dictionary<int, RecordPerson> recordPersonRows = await RecordPersonsByPositionAsync(found.Id, ct);
        Dictionary<string, RecordRef> recordPersons = [];
        for (int index = 0; index < bundle.RecordPersons!.Count; index++)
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
        for (int index = 0; index < bundle.Claims!.Count; index++)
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
            operations.Add(new CreateSourceOperation(SourceRef, source.Title, source.TemplateKey, fields, repository, derivedFrom, source.Notes));
            return new RecordRef(null, SourceRef);
        }

        if (existingSource.TemplateKey != source.TemplateKey || !FieldsEqual(existingSource.Fields, source.Fields) || existingSource.Notes != source.Notes
            || existingSource.RepositoryId != repository?.Id || (repository is { } named && named.Id is null)
            || existingSource.DerivedFromSourceId != derivedFrom?.Id)
        {
            operations.Add(new UpdateSourceOperation(null, new RecordRef(existingSource.Id, null), source.Title, source.TemplateKey, fields, repository, derivedFrom, source.Notes));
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

    // One entry name per item, at its position. A name's person is the one its personId gives, else the one that already
    // carries the external ID its person gives, else a new person made in the same batch; two names that give the same
    // external ID share one person.
    // A name already stored at its position keeps the person it is linked to, is updated when its text differs, and is linked
    // when it has no person yet and the bundle gives one.
    // Returns the person each name's ref stands for, null for a name linked to nobody.
    private async Task<Dictionary<string, RecordRef?>> AddNameOperationsAsync(
        IReadOnlyList<NewEntryName> names, RecordRef citation, List<BatchOperation> operations, IReadOnlyDictionary<int, EntryName> stored, CancellationToken ct)
    {
        Dictionary<string, RecordRef?> namePeople = [];
        Dictionary<(string System, string Value), RecordRef> peopleByExternalId = [];
        for (int index = 0; index < names.Count; index++)
        {
            NewEntryName name = names[index];
            stored.TryGetValue(index, out EntryName? row);
            RecordRef? person = row?.PersonId is { } linkedId
                ? new RecordRef(linkedId, null)
                : name.PersonId is { } personId ? new RecordRef(personId, null) : null;
            if (row?.PersonId is null && name.Person is { } newPerson)
            {
                NewExternalId? externalId = newPerson.ExternalId;
                if (externalId is not null && peopleByExternalId.TryGetValue((externalId.System, externalId.Value), out RecordRef seen))
                {
                    person = seen;
                }
                else if (externalId is not null && await ExternalIdService.FindPersonAsync(db, externalId, ct) is { } existingId)
                {
                    person = new RecordRef(existingId, null);
                }
                else
                {
                    string personRef = $"person:{index}";
                    operations.AddRange(conclusions.PersonOperations(
                        new NewPerson(newPerson.NameAsWritten, newPerson.Sex, newPerson.LivingStatus, newPerson.NameParts), personRef, $"person-name:{index}"));
                    person = new RecordRef(null, personRef);
                    if (externalId is not null)
                    {
                        operations.Add(new CreateExternalIdOperation(null, BatchExecutor.PersonRecordType, person.Value, externalId.System, externalId.Value));
                    }
                }

                if (externalId is not null)
                {
                    peopleByExternalId[(externalId.System, externalId.Value)] = person.Value;
                }
            }

            if (row is null)
            {
                operations.Add(new CreateEntryNameOperation(null, citation, index, name.NameAsWritten, name.Description, person));
            }
            else
            {
                RecordRef rowReference = new(row.Id, null);
                if (row.NameAsWritten != name.NameAsWritten || row.Description != name.Description)
                {
                    operations.Add(new UpdateEntryNameOperation(null, rowReference, name.NameAsWritten, name.Description));
                }

                if (row.PersonId is null && person is { } toLink)
                {
                    operations.Add(new LinkEntryNameOperation(null, rowReference, toLink));
                }
            }

            namePeople[name.Ref] = person;
        }

        return namePeople;
    }

    // What a fact of the bundle is while the bundle is read: one the bundle creates, or an existing one it points at.
    // A pointing item fills blanks in the working values, and the one batch writes them once.
    private sealed class FactPlan(RecordRef target, bool created, FactDetails details)
    {
        public RecordRef Target { get; } = target;

        public bool Created { get; } = created;

        public bool Changed { get; set; }

        public string? Type { get; init; }

        public int Order { get; init; }

        public FactDetails Details { get; private set; } = details;

        public List<NewEntryFactParticipant> Participants { get; init; } = [];

        public List<RecordRef> People { get; init; } = [];

        public void Set(FactDetails details)
        {
            if (details != Details)
            {
                Details = details;
                Changed = true;
            }
        }
    }

    // What a fact says besides its type and its people.
    private sealed record FactDetails(string? Value, string? DateAsWritten, string? Date, string? PlaceAsWritten, Guid? PlaceId)
    {
        public static FactDetails Of(NewEntryFact item) => new(item.Value, item.DateAsWritten, item.Date, item.PlaceAsWritten, item.PlaceId);

        public static FactDetails Of(Fact fact) => new(fact.Value, fact.DateAsWritten, fact.Date, fact.PlaceAsWritten, fact.PlaceId);

        public RecordRef? Place => PlaceId is { } placeId ? new RecordRef(placeId, null) : null;
    }

    // The facts and relationships of the bundle, each with a link to the citation. An item whose position already has a link keeps
    // it: the link's quote and note are updated, the fact or relationship it created is updated where the bundle differs, and one
    // it only cites is left alone beyond filling blanks. An item with no link at its position gets a new one.
    private async Task AddFactAndRelationshipOperationsAsync(
        SourceBundle bundle,
        RecordRef citation,
        Dictionary<string, RecordRef?> namePeople,
        List<BatchOperation> operations,
        IReadOnlyDictionary<int, CitationLink> factLinks,
        IReadOnlyDictionary<int, CitationLink> relationshipLinks,
        CancellationToken ct)
    {
        RecordRef PersonOf(string name) =>
            namePeople[name] ?? throw new BatchRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");

        List<FactPlan> plans = [];
        Dictionary<RecordRef, FactPlan> plansByTarget = [];
        Dictionary<string, FactPlan> plansByRef = new(StringComparer.Ordinal);
        Dictionary<(RecordRef Person, string Type), int> highestOrder = [];
        List<(FactPlan Plan, NewEntryFact Item, bool Created, CitationLink? Link)> factItems = [];
        IReadOnlyList<NewEntryFact> facts = bundle.Facts ?? [];
        for (int index = 0; index < facts.Count; index++)
        {
            NewEntryFact item = facts[index];
            FactPlan plan;
            bool created = item.Type is not null;
            factLinks.TryGetValue(index, out CitationLink? factLink);
            if (factLink is not null)
            {
                plan = await StoredFactPlanAsync(factLink, item, index, PersonOf, plans, plansByTarget, plansByRef, ct);
                ApplyGiven(plan, item, factLink.CreatedTarget);
            }
            else if (created)
            {
                List<RecordRef> people = item.Participants!.Select(p => PersonOf(p.Name)).ToList();
                if (item.Type == Vocabulary.Marriage && people[0] == people[1])
                {
                    throw new BatchRejectedException("invalid_participants", $"Fact {index} is a marriage, so its two spouses must be different people.");
                }

                int order = item.Order ?? await NextOrderAsync(people[0], item.Type!, highestOrder, ct);
                highestOrder[(people[0], item.Type!)] = order;
                plan = new FactPlan(new RecordRef(null, FactRef(index)), true, FactDetails.Of(item))
                {
                    Type = item.Type,
                    Order = order,
                    Participants = [.. item.Participants!],
                    People = people,
                };
                plans.Add(plan);
                plansByTarget[plan.Target] = plan;
            }
            else
            {
                plan = item.SameAs is { } sameAs ? plansByRef[sameAs] : await ExistingFactPlanAsync(item.FactId!.Value, plans, plansByTarget, ct);
                FillBlanks(plan, item);
            }

            if (item.Ref is not null)
            {
                plansByRef[item.Ref] = plan;
            }

            factItems.Add((plan, item, created, factLink));
        }

        foreach (FactPlan plan in plans)
        {
            if (plan.Created)
            {
                string reference = plan.Target.Ref!;
                operations.Add(new CreateFactOperation(
                    reference, plan.Type!, plan.Details.Value, plan.Details.DateAsWritten, plan.Details.PlaceAsWritten, plan.Details.Date, plan.Details.Place, plan.Order));
                for (int position = 0; position < plan.Participants.Count; position++)
                {
                    operations.Add(new CreateFactParticipantOperation(
                        null, plan.Target, plan.People[position], plan.Participants[position].Role, plan.Participants[position].RoleAsWritten, true));
                }
            }
            else if (plan.Changed)
            {
                operations.Add(new UpdateFactOperation(
                    null, plan.Target, plan.Details.Value, plan.Details.DateAsWritten, plan.Details.PlaceAsWritten, plan.Details.Date, plan.Details.Place));
            }
        }

        List<(RecordRef Target, NewEntryRelationship Item, bool Created, CitationLink? Link)> relationshipItems = [];
        List<(string Kind, RecordRef From, RecordRef To, RecordRef Target)> relationships = [];
        IReadOnlyList<NewEntryRelationship> bundleRelationships = bundle.Relationships ?? [];
        for (int index = 0; index < bundleRelationships.Count; index++)
        {
            NewEntryRelationship item = bundleRelationships[index];
            RecordRef from = PersonOf(item.From);
            RecordRef to = PersonOf(item.To);
            if (from == to)
            {
                throw new BatchRejectedException("invalid_participants", $"Relationship {index} joins one person to themself.");
            }

            if (relationshipLinks.TryGetValue(index, out CitationLink? relationshipLink))
            {
                Relationship stored = await CheckStoredRelationshipAsync(relationshipLink, item, from, to, ct);
                if (relationshipLink.CreatedTarget)
                {
                    string relationshipType = item.RelationshipType ?? stored.RelationshipType;
                    string? status = item.Status ?? stored.Status;
                    if (relationshipType != stored.RelationshipType || status != stored.Status)
                    {
                        operations.Add(new UpdateRelationshipOperation(null, new RecordRef(stored.Id, null), relationshipType, status));
                    }
                }

                RecordRef storedReference = new(stored.Id, null);
                if (!relationships.Any(r => r.Target == storedReference))
                {
                    relationships.Add((item.Kind, from, to, storedReference));
                }

                relationshipItems.Add((storedReference, item, false, relationshipLink));
                continue;
            }

            RecordRef? target = relationships
                .Where(r => r.Kind == item.Kind && SamePair(item.Kind, r.From, r.To, from, to))
                .Select(r => (RecordRef?)r.Target)
                .FirstOrDefault();
            target ??= await ExistingRelationshipAsync(item.Kind, from, to, ct);
            bool created = target is null;
            if (created)
            {
                target = new RecordRef(null, RelationshipRef(index));
                operations.Add(new CreateRelationshipOperation(
                    target.Value.Ref,
                    item.Kind,
                    from,
                    to,
                    item.RelationshipType ?? Vocabulary.DefaultRelationshipType(item.Kind),
                    item.Status ?? Vocabulary.DefaultRelationshipStatus(item.Kind),
                    item.Order ?? 0));
                relationships.Add((item.Kind, from, to, target.Value));
            }

            relationshipItems.Add((target!.Value, item, created, null));
        }

        void AddLink(int position, RecordRef? fact, RecordRef? relationship, string? quote, string? note, bool created, CitationLink? link)
        {
            if (link is null)
            {
                operations.Add(new CreateCitationLinkOperation(null, citation, position, fact, relationship, quote, note, created));
            }
            else if (link.Quote != quote || link.Note != note)
            {
                operations.Add(new UpdateCitationLinkOperation(null, new RecordRef(link.Id, null), quote, note));
            }
        }

        for (int index = 0; index < factItems.Count; index++)
        {
            (FactPlan plan, NewEntryFact item, bool created, CitationLink? link) = factItems[index];
            AddLink(index, plan.Target, null, item.Quote, item.Note, created, link);
        }

        for (int index = 0; index < relationshipItems.Count; index++)
        {
            (RecordRef target, NewEntryRelationship item, bool created, CitationLink? link) = relationshipItems[index];
            AddLink(index, null, target, item.Quote, item.Note, created, link);
        }
    }

    // A pointing item fills what the fact leaves blank, a date or a place with its as-written text together, and changes nothing else.
    private static void FillBlanks(FactPlan plan, NewEntryFact item)
    {
        FactDetails stored = plan.Details;
        bool fillValue = string.IsNullOrEmpty(stored.Value) && !string.IsNullOrEmpty(item.Value);
        bool fillDate = string.IsNullOrEmpty(stored.DateAsWritten) && string.IsNullOrEmpty(stored.Date)
            && (!string.IsNullOrEmpty(item.DateAsWritten) || !string.IsNullOrEmpty(item.Date));
        bool fillPlace = string.IsNullOrEmpty(stored.PlaceAsWritten) && stored.PlaceId is null
            && (!string.IsNullOrEmpty(item.PlaceAsWritten) || item.PlaceId is not null);
        plan.Set(new FactDetails(
            fillValue ? item.Value : stored.Value,
            fillDate ? item.DateAsWritten : stored.DateAsWritten,
            fillDate ? item.Date : stored.Date,
            fillPlace ? item.PlaceAsWritten : stored.PlaceAsWritten,
            fillPlace ? item.PlaceId : stored.PlaceId));
    }

    // The fact a bundle created updates in the fields the item gives that differ.
    private static void ApplyGiven(FactPlan plan, NewEntryFact item, bool createdByEntry)
    {
        if (!createdByEntry)
        {
            FillBlanks(plan, item);
            return;
        }

        FactDetails stored = plan.Details;
        plan.Set(new FactDetails(
            item.Value ?? stored.Value,
            item.DateAsWritten ?? stored.DateAsWritten,
            item.Date ?? stored.Date,
            item.PlaceAsWritten ?? stored.PlaceAsWritten,
            item.PlaceId ?? stored.PlaceId));
    }

    // The plan of the fact a stored link cites, once the item is shown to be that fact: the same type and people for a new fact,
    // the same ID for one that points at a fact.
    private async Task<FactPlan> StoredFactPlanAsync(
        CitationLink link,
        NewEntryFact item,
        int index,
        Func<string, RecordRef> personOf,
        List<FactPlan> plans,
        Dictionary<RecordRef, FactPlan> plansByTarget,
        Dictionary<string, FactPlan> plansByRef,
        CancellationToken ct)
    {
        Guid factId = link.FactId!.Value;
        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new BatchRejectedException("fact_mismatch", $"The fact stored at position {index} no longer exists.");
        bool same;
        if (item.Type is not null)
        {
            List<Guid> stored = await db.FactParticipants.AsNoTracking().Where(p => p.FactId == factId).Select(p => p.PersonId).ToListAsync(ct);
            List<Guid?> givenPersonIds = item.Participants!.Select(p => personOf(p.Name).Id).ToList();
            same = item.Type == fact.Type
                && givenPersonIds.Count == stored.Count
                && givenPersonIds.All(id => id is not null)
                && givenPersonIds.Select(id => id!.Value).Order().SequenceEqual(stored.Order());
        }
        else
        {
            same = item.FactId is { } pointedAt
                ? pointedAt == factId
                : plansByRef[item.SameAs!].Target.Id == factId;
        }

        if (!same)
        {
            throw new BatchRejectedException(
                "fact_mismatch",
                $"Fact {index} is not the fact this entry stored at that position. A bundle loaded again keeps its facts in the same order; add new ones at the end.");
        }

        return await ExistingFactPlanAsync(factId, plans, plansByTarget, ct);
    }

    // The relationship a stored link cites, once the item is shown to be that relationship: the same kind and the same two people,
    // a couple in either order.
    private async Task<Relationship> CheckStoredRelationshipAsync(CitationLink link, NewEntryRelationship item, RecordRef from, RecordRef to, CancellationToken ct)
    {
        Guid relationshipId = link.RelationshipId!.Value;
        Relationship relationship = await db.Relationships.AsNoTracking().FirstOrDefaultAsync(r => r.Id == relationshipId, ct)
            ?? throw new BatchRejectedException("relationship_mismatch", "The relationship stored at this position no longer exists.");
        if (relationship.Kind != item.Kind || !SamePair<Guid?>(item.Kind, relationship.FromPersonId, relationship.ToPersonId, from.Id, to.Id))
        {
            throw new BatchRejectedException(
                "relationship_mismatch",
                "A relationship is not the one this entry stored at that position. A bundle loaded again keeps its relationships in the same order; add new ones at the end.");
        }

        return relationship;
    }

    private async Task<FactPlan> ExistingFactPlanAsync(Guid factId, List<FactPlan> plans, Dictionary<RecordRef, FactPlan> plansByTarget, CancellationToken ct)
    {
        RecordRef target = new(factId, null);
        if (plansByTarget.TryGetValue(target, out FactPlan? known))
        {
            return known;
        }

        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new BatchRejectedException("record_not_found", $"The fact {factId} does not exist in this tree.");
        FactPlan plan = new(target, false, FactDetails.Of(fact)) { Type = fact.Type };
        plans.Add(plan);
        plansByTarget[target] = plan;
        return plan;
    }

    // One more than the highest order among the live facts of the type the person takes part in, counting the bundle's own; 0 when there are none.
    private async Task<int> NextOrderAsync(RecordRef person, string type, Dictionary<(RecordRef Person, string Type), int> inBundle, CancellationToken ct)
    {
        int? highest = inBundle.TryGetValue((person, type), out int seen) ? seen : null;
        if (person.Id is { } personId)
        {
            int? stored = await db.FactParticipants.AsNoTracking()
                .Where(p => p.PersonId == personId)
                .Join(db.Facts.Where(f => f.Type == type), p => p.FactId, f => f.Id, (p, f) => (int?)f.Order)
                .MaxAsync(ct);
            highest = stored is null ? highest : Math.Max(stored.Value, highest ?? stored.Value);
        }

        return highest is { } value ? value + 1 : 0;
    }

    // Whether two relationships of one kind join the same two people: in the same direction, or for a couple in either.
    private static bool SamePair<T>(string kind, T from, T to, T otherFrom, T otherTo)
    {
        EqualityComparer<T> equal = EqualityComparer<T>.Default;
        return (equal.Equals(from, otherFrom) && equal.Equals(to, otherTo))
            || (kind == Vocabulary.Couple && equal.Equals(from, otherTo) && equal.Equals(to, otherFrom));
    }

    // The live relationship of the kind between the two people: a couple in either direction; the lowest order, then the earliest ID.
    // The query states the rule of SamePair in a form the database can run; the two change together.
    private async Task<RecordRef?> ExistingRelationshipAsync(string kind, RecordRef from, RecordRef to, CancellationToken ct)
    {
        if (from.Id is not { } fromId || to.Id is not { } toId)
        {
            return null;
        }

        bool couple = kind == Vocabulary.Couple;
        Guid? found = await db.Relationships.AsNoTracking()
            .Where(r => r.Kind == kind && ((r.FromPersonId == fromId && r.ToPersonId == toId) || (couple && r.FromPersonId == toId && r.ToPersonId == fromId)))
            .OrderBy(r => r.Order)
            .ThenBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);
        return found is { } id ? new RecordRef(id, null) : null;
    }

    private static string FactRef(int index) => $"fact:{index}";

    private static string RelationshipRef(int index) => $"relationship:{index}";

    // Built from the database, so a re-run sees the persons the record-persons are linked to now.
    private async Task<SourceBundleResult> ResultAsync(SourceBundle bundle, Guid? batchId, Guid citationId, bool created, CancellationToken ct)
    {
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        if (bundle.Names is { } names)
        {
            (Dictionary<int, EntryName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredEntryRowsAsync(citationId, ct);
            return new SourceBundleResult(
                batchId,
                sourceId,
                citationId,
                created,
                [],
                [],
                names.Select((n, index) => (Name: n, Index: index))
                    .Where(item => nameRows.ContainsKey(item.Index))
                    .Select(item => new EntryNameId(item.Name.Ref, nameRows[item.Index].Id, nameRows[item.Index].PersonId))
                    .ToList(),
                Enumerable.Range(0, bundle.Facts?.Count ?? 0)
                    .Where(factLinks.ContainsKey)
                    .Select(i => new EntryFactId(factLinks[i].FactId!.Value, factLinks[i].Id, factLinks[i].CreatedTarget))
                    .ToList(),
                Enumerable.Range(0, bundle.Relationships?.Count ?? 0)
                    .Where(relationshipLinks.ContainsKey)
                    .Select(i => new EntryRelationshipId(relationshipLinks[i].RelationshipId!.Value, relationshipLinks[i].Id, relationshipLinks[i].CreatedTarget))
                    .ToList());
        }

        Dictionary<int, RecordPerson> recordPersonRows = await RecordPersonsByPositionAsync(citationId, ct);
        Dictionary<int, Claim> claimRows = await ClaimsByPositionAsync(citationId, ct);
        Dictionary<Guid, IdentityLink> links = await BatchExecutor.AssertedLinksAsync(db, recordPersonRows.Values.Select(r => r.Id).ToList(), ct);

        return new SourceBundleResult(
            batchId,
            sourceId,
            citationId,
            created,
            bundle.RecordPersons!
                .Select((p, index) => new RecordPersonId(p.Ref, recordPersonRows[index].Id, links.TryGetValue(recordPersonRows[index].Id, out IdentityLink? link) ? link.PersonId : null))
                .ToList(),
            Enumerable.Range(0, bundle.Claims!.Count).Select(i => claimRows[i].Id).ToList(),
            [],
            [],
            []);
    }

    // An entry's stored names by position, and its citation links by position: those to a fact and those to a relationship are numbered separately.
    private async Task<(Dictionary<int, EntryName> Names, Dictionary<int, CitationLink> FactLinks, Dictionary<int, CitationLink> RelationshipLinks)> StoredEntryRowsAsync(Guid citationId, CancellationToken ct)
    {
        List<EntryName> names = await db.EntryNames.AsNoTracking().Where(n => n.CitationId == citationId).OrderBy(n => n.Id).ToListAsync(ct);
        List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(l => l.CitationId == citationId).OrderBy(l => l.Id).ToListAsync(ct);
        return (
            ByPosition(names, n => n.Position),
            ByPosition(links.Where(l => l.FactId is not null), l => l.Position),
            ByPosition(links.Where(l => l.RelationshipId is not null), l => l.Position));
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