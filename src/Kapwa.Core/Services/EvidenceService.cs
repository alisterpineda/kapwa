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

public class EvidenceService(BatchExecutor executor, KapwaDbContext db, ConclusionService conclusions)
{
    private const string SourceRef = "source";
    private const string CitationRef = "citation";
    private const string RepositoryRef = "repository";

    public async Task<SourceBundleResult> AddSourceBundleAsync(Actor actor, SourceBundle bundle, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        if ((bundle.SourceId is null) == (bundle.Source is null))
        {
            throw new BatchRejectedException("invalid_bundle", "Give exactly one of sourceId and source.");
        }

        if (bundle.Citation is null)
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle needs a citation.");
        }

        if (bundle.Names is null)
        {
            throw new BatchRejectedException("invalid_bundle", "A bundle needs a list of names.");
        }

        ValidateNames(bundle);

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

        string fingerprint = JsonSerializer.Serialize(new { bundle });
        BatchResult? stored = await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct);

        // Several live sources can share the bundle's title. The one that already holds the citation is the bundle's source,
        // and with no citation found it is the earliest.
        List<Source> titledSources = bundle.Source is { } titled
            ? await db.Sources.AsNoTracking().Where(s => s.Title == titled.Title).OrderBy(s => s.Id).ToListAsync(ct)
            : [];
        IReadOnlyList<Guid> candidateSourceIds = bundle.SourceId is { } givenSourceId ? [givenSourceId] : titledSources.Select(s => s.Id).ToList();

        Citation? found = await FindCitationAsync(citation, candidateSourceIds, ct);
        Source? existingSource = titledSources.FirstOrDefault(s => s.Id == found?.SourceId) ?? titledSources.FirstOrDefault();
        HandEdits edits = new(db);
        if (found is not null && bundle.Source is not null && existingSource?.Id != found.SourceId)
        {
            // A citation found by its external ID stays with its source when that source was edited in the browser, whatever title the bundle gives.
            await edits.LoadAsync(BatchExecutor.SourceRecordType, [found.SourceId], ct);
            if (edits.Edited(BatchExecutor.SourceRecordType, found.SourceId))
            {
                existingSource = await db.Sources.AsNoTracking().FirstOrDefaultAsync(s => s.Id == found.SourceId, ct) ?? existingSource;
            }
        }

        Guid? knownSourceId = bundle.SourceId ?? existingSource?.Id;
        if (found is not null && found.SourceId != knownSourceId)
        {
            throw new BatchRejectedException("citation_exists", "The citation already belongs to a different source.");
        }

        BatchResult? batch = null;
        if (stored is null)
        {
            List<BatchOperation> operations = found is null
                ? await NewBundleOperationsAsync(bundle, existingSource, edits, ct)
                : await ReloadOperationsAsync(bundle, found, existingSource, edits, ct);
            if (operations.Count > 0)
            {
                batch = await executor.ExecuteAsync(actor, new BatchRequest(operations, idempotencyKey, fingerprint), ct);
            }
        }

        BatchResult? ran = stored ?? batch;
        Guid citationId = found?.Id
            ?? ran?.Results.FirstOrDefault(r => r.Ref == CitationRef)?.RecordId
            ?? throw ReplayedCitationGone();
        bool created = ran is not null ? ran.Results.Any(r => r.Ref == CitationRef) : found is null;
        return await ResultAsync(bundle, ran?.BatchId, citationId, created, edits, ct);
    }

    // The refusal of a retried load whose citation is gone: the stored batch names none, or its citation was deleted since.
    private static BatchRejectedException ReplayedCitationGone() =>
        new("record_not_found", "The citation of the replayed batch no longer exists.");

    private static void ValidateNames(SourceBundle bundle)
    {
        if (bundle.Names.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A name must not be null.");
        }

        HashSet<string> refs = new(StringComparer.Ordinal);
        foreach (NewCitationName name in bundle.Names)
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
    private static void ValidateFacts(IReadOnlyList<NewCitationFact>? facts, HashSet<string> nameRefs)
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
            NewCitationFact fact = facts[index];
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

    private static void ValidateNewFact(NewCitationFact fact, int index, HashSet<string> nameRefs)
    {
        BatchExecutor.CheckMember(fact.Type ?? string.Empty, Vocabulary.FactTypes, "unknown_type", "The fact type");
        ParticipantRules.RequireList(fact.Participants, $"Fact {index}");
        foreach (NewCitationFactParticipant participant in fact.Participants!)
        {
            if (participant.Name is null || !nameRefs.Contains(participant.Name))
            {
                throw new BatchRejectedException("unknown_ref", $"The name {participant.Name} in fact {index} is not a name of the bundle.");
            }

            BatchExecutor.CheckMember(participant.Role ?? string.Empty, Vocabulary.Roles, "unknown_role", "The role");
        }

        ParticipantRules.RequireParticipants(fact.Participants, p => p.Role, p => p.Name, fact.Type!, $"Fact {index}");
    }

    private static void ValidateRelationships(IReadOnlyList<NewCitationRelationship>? relationships, HashSet<string> nameRefs)
    {
        if (relationships is null)
        {
            return;
        }

        if (relationships.Contains(null!))
        {
            throw new BatchRejectedException("invalid_bundle", "A relationship must not be null.");
        }

        foreach (NewCitationRelationship relationship in relationships)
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
    private async Task<List<BatchOperation>> NewBundleOperationsAsync(SourceBundle bundle, Source? existingSource, HandEdits edits, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        RecordRef sourceReference = await AddSourceOperationsAsync(bundle, existingSource, operations, edits, ct);

        NewCitation citation = bundle.Citation;
        operations.Add(new CreateCitationOperation(
            CitationRef, sourceReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
            citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate,
            citation.ExternalId is not null, citation.Notes));

        RecordRef citationReference = new(null, CitationRef);
        if (citation.ExternalId is { } externalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        Dictionary<string, RecordRef?> people = await AddNameOperationsAsync(bundle.Names, citationReference, operations, new Dictionary<int, CitationName>(), edits, ct);
        await AddFactAndRelationshipOperationsAsync(bundle, citationReference, people, operations, new Dictionary<int, CitationLink>(), new Dictionary<int, CitationLink>(), edits, ct);
        return operations;
    }

    // The operations that bring a citation already in the tree up to the bundle: nothing for what is equal, an update for
    // what differs and a create for a position the tree lacks. What the bundle does not mention is left alone.
    private async Task<List<BatchOperation>> ReloadOperationsAsync(SourceBundle bundle, Citation found, Source? existingSource, HandEdits edits, CancellationToken ct)
    {
        List<BatchOperation> operations = [];
        await AddSourceOperationsAsync(bundle, existingSource, operations, edits, ct);

        NewCitation citation = bundle.Citation;
        List<ExternalId> externalIds = await db.ExternalIds.AsNoTracking()
            .Where(e => e.RecordType == BatchExecutor.CitationRecordType && e.RecordId == found.Id)
            .ToListAsync(ct);
        bool hasExternalId = externalIds.Count > 0;
        if (citation.ExternalId is { } given && externalIds.Any(e => e.System == given.System && e.Value != given.Value))
        {
            // The citation was matched on its source and locators, but it is known under another external ID: the bundle is a different citation.
            throw new BatchRejectedException("citation_exists", "The citation with this film, image number and entry number already has a different external ID.");
        }

        RecordRef citationReference = new(found.Id, null);
        bool citationDiffers = found.Book != citation.Book || found.Folio != citation.Folio || found.FolioSide != citation.FolioSide
            || found.EntryNumber != citation.EntryNumber || found.Film != citation.Film || found.ImageNumber != citation.ImageNumber
            || found.Url != citation.Url || found.AccessDate != citation.AccessDate || found.Notes != citation.Notes;
        await edits.LoadAsync(BatchExecutor.CitationRecordType, [found.Id], ct);
        if (citationDiffers && edits.Edited(BatchExecutor.CitationRecordType, found.Id))
        {
            edits.Skip(new SkippedRow(BatchExecutor.CitationRecordType, found.Id, HandEdits.EditedByHand));
        }
        else if (citationDiffers)
        {
            operations.Add(new UpdateCitationOperation(
                null, citationReference, citation.Book, citation.Folio, citation.FolioSide, citation.EntryNumber,
                citation.Film, citation.ImageNumber, citation.Url, citation.AccessDate,
                hasExternalId || citation.ExternalId is not null, citation.Notes));
        }

        if (citation.ExternalId is { } externalId && !hasExternalId)
        {
            operations.Add(new CreateExternalIdOperation(null, BatchExecutor.CitationRecordType, citationReference, externalId.System, externalId.Value));
        }

        (Dictionary<int, CitationName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredCitationRowsAsync(found.Id, withDeleted: true, ct);
        await LoadCitationEditsAsync(edits, nameRows, factLinks, relationshipLinks, ct);
        Dictionary<string, RecordRef?> people = await AddNameOperationsAsync(bundle.Names, citationReference, operations, nameRows, edits, ct);
        await AddFactAndRelationshipOperationsAsync(bundle, citationReference, people, operations, factLinks, relationshipLinks, edits, ct);
        return operations;
    }

    // The live repository with this name, the same one wherever a source is given a repository by name.
    internal static Task<Guid?> FindRepositoryIdAsync(KapwaDbContext db, string name, CancellationToken ct) =>
        db.Repositories.AsNoTracking()
            .Where(r => r.Name == name)
            .OrderBy(r => r.Id)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

    // The source of a bundle: a new one is created, and a live one with the title the bundle gives is updated when its values differ.
    // A source edited in the browser is left as it is, and no repository is made for it. Returns the reference the citation uses.
    private async Task<RecordRef> AddSourceOperationsAsync(SourceBundle bundle, Source? existingSource, List<BatchOperation> operations, HandEdits edits, CancellationToken ct)
    {
        if (bundle.Source is not { } source)
        {
            return new RecordRef(bundle.SourceId, null);
        }

        bool handEdited = false;
        if (existingSource is not null)
        {
            await edits.LoadAsync(BatchExecutor.SourceRecordType, [existingSource.Id], ct);
            handEdited = edits.Edited(BatchExecutor.SourceRecordType, existingSource.Id);
        }

        RecordRef? repository = null;
        if (source.RepositoryName is { } repositoryName)
        {
            BatchExecutor.CheckText(repositoryName, TextLimits.Short);
            Guid? existingId = await FindRepositoryIdAsync(db, repositoryName, ct);
            if (existingId is { } found)
            {
                repository = new RecordRef(found, null);
            }
            else
            {
                if (!handEdited)
                {
                    operations.Add(new CreateRepositoryOperation(RepositoryRef, repositoryName));
                }

                repository = new RecordRef(null, RepositoryRef);
            }
        }

        RecordRef? derivedFrom = source.DerivedFromSourceId is { } derivedFromId ? new RecordRef(derivedFromId, null) : null;
        if (existingSource is null)
        {
            operations.Add(new CreateSourceOperation(SourceRef, source.Title, repository, derivedFrom, source.Notes));
            return new RecordRef(null, SourceRef);
        }

        if (existingSource.Notes != source.Notes
            || existingSource.RepositoryId != repository?.Id || (repository is { } named && named.Id is null)
            || existingSource.DerivedFromSourceId != derivedFrom?.Id)
        {
            if (handEdited)
            {
                edits.Skip(new SkippedRow(BatchExecutor.SourceRecordType, existingSource.Id, HandEdits.EditedByHand));
                return new RecordRef(existingSource.Id, null);
            }

            operations.Add(new UpdateSourceOperation(null, new RecordRef(existingSource.Id, null), source.Title, repository, derivedFrom, source.Notes));
        }

        return new RecordRef(existingSource.Id, null);
    }

    // One citation name per item, at its position. A name's person is the one its personId gives, else the one that already
    // carries the external ID its person gives, else a new person made in the same batch; two names that give the same
    // external ID share one person.
    // A name already stored at its position keeps the person it is linked to, is updated when its text differs, and is linked
    // when it has no person yet and the bundle gives one.
    // Returns the person each name's ref stands for, null for a name linked to nobody.
    private async Task<Dictionary<string, RecordRef?>> AddNameOperationsAsync(
        IReadOnlyList<NewCitationName> names, RecordRef citation, List<BatchOperation> operations, IReadOnlyDictionary<int, CitationName> stored, HandEdits edits, CancellationToken ct)
    {
        Dictionary<string, RecordRef?> namePeople = [];
        Dictionary<(string System, string Value), RecordRef> peopleByExternalId = [];
        for (int index = 0; index < names.Count; index++)
        {
            NewCitationName name = names[index];
            stored.TryGetValue(index, out CitationName? row);
            if (row is not null
                && (row.DeletedAt is not null
                    || edits.Edited(BatchExecutor.CitationNameRecordType, row.Id)
                    || edits.Made(BatchExecutor.CitationNameRecordType, row.Id)))
            {
                namePeople[name.Ref] = LeaveNameAlone(name, row, edits);
                continue;
            }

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
                operations.Add(new CreateCitationNameOperation(null, citation, index, name.NameAsWritten, name.Description, person));
            }
            else
            {
                RecordRef rowReference = new(row.Id, null);
                if (row.NameAsWritten != name.NameAsWritten || row.Description != name.Description)
                {
                    operations.Add(new UpdateCitationNameOperation(null, rowReference, name.NameAsWritten, name.Description));
                }

                if (row.PersonId is null && person is { } toLink)
                {
                    operations.Add(new LinkCitationNameOperation(null, rowReference, toLink));
                }
            }

            namePeople[name.Ref] = person;
        }

        return namePeople;
    }

    // A name deleted, edited or made in the browser gets no update and no link, and the bundle's person for it is ignored: no person is looked up,
    // made or given an external ID. A name made in the browser, or deleted, stands for nobody; an edited one for the person it holds, if any.
    // Returns the person the name's ref stands for.
    private static RecordRef? LeaveNameAlone(NewCitationName name, CitationName row, HandEdits edits)
    {
        bool deleted = row.DeletedAt is not null;
        bool made = !deleted && edits.Made(BatchExecutor.CitationNameRecordType, row.Id);
        RecordRef? held = !deleted && !made && row.PersonId is { } personId ? new RecordRef(personId, null) : null;
        SkippedRow skipped = new(BatchExecutor.CitationNameRecordType, row.Id, deleted ? HandEdits.DeletedByHand : HandEdits.EditedByHand);
        if (held is null)
        {
            edits.NamesForNobody[name.Ref] = skipped;
        }
        else
        {
            edits.NamesKeptAsEdited[name.Ref] = skipped;
        }

        bool wouldChange = deleted || made
            || row.NameAsWritten != name.NameAsWritten || row.Description != name.Description
            || (row.PersonId is null && (name.PersonId is not null || name.Person is not null));
        if (wouldChange)
        {
            edits.Skip(skipped);
        }

        return held;
    }

    // What a fact of the bundle is while the bundle is read: one the bundle creates, or an existing one it points at.
    // A pointing item fills blanks in the working values, and the one batch writes them once.
    private sealed class FactPlan(RecordRef target, bool created, FactDetails details)
    {
        public RecordRef Target { get; } = target;

        public bool Created { get; } = created;

        public bool Changed { get; set; }

        // Whether the fact was edited in the browser, so a load leaves its values alone.
        public bool Edited { get; init; }

        public string? Type { get; init; }

        public int Order { get; init; }

        public FactDetails Details { get; private set; } = details;

        public List<NewCitationFactParticipant> Participants { get; init; } = [];

        public List<RecordRef> People { get; init; } = [];

        public void Restore(FactDetails details, bool changed)
        {
            Details = details;
            Changed = changed;
        }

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
        public static FactDetails Of(NewCitationFact item) => new(item.Value, item.DateAsWritten, item.Date, item.PlaceAsWritten, item.PlaceId);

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
        HandEdits edits,
        CancellationToken ct)
    {
        SkippedRow? LinkReason(CitationLink? link) => link switch
        {
            null => null,
            { DeletedAt: not null } => new SkippedRow(BatchExecutor.CitationLinkRecordType, link.Id, HandEdits.DeletedByHand),
            _ when edits.Made(BatchExecutor.CitationLinkRecordType, link.Id) => new SkippedRow(BatchExecutor.CitationLinkRecordType, link.Id, HandEdits.EditedByHand),
            _ => null,
        };

        SkippedRow? NameReason(IEnumerable<string?> names) =>
            names.Select(n => n is not null && edits.NamesForNobody.TryGetValue(n, out SkippedRow? row) ? row : null).FirstOrDefault(row => row is not null);

        // The first of the names that was edited in the browser and still holds a person, who may no longer be the one the citation's stored rows are about.
        SkippedRow? EditedNameReason(IEnumerable<string?> names) =>
            names.Select(n => n is not null && edits.NamesKeptAsEdited.TryGetValue(n, out SkippedRow? row) ? row : null).FirstOrDefault(row => row is not null);

        RecordRef PersonOf(string name) =>
            namePeople[name] ?? throw new BatchRejectedException("participant_not_linked", $"The name {name} is not linked to a person.");

        Dictionary<string, SkippedRow> skippedRefs = new(StringComparer.Ordinal);
        void SkipFact(int index, NewCitationFact item, SkippedRow reason)
        {
            edits.Skip(reason);
            edits.SkippedFacts.Add(index);
            if (item.Ref is not null)
            {
                skippedRefs[item.Ref] = reason;
            }
        }

        List<FactPlan> plans = [];
        Dictionary<RecordRef, FactPlan> plansByTarget = [];
        Dictionary<string, FactPlan> plansByRef = new(StringComparer.Ordinal);
        Dictionary<(RecordRef Person, string Type), int> highestOrder = [];
        List<(int Position, FactPlan Plan, NewCitationFact Item, bool Created, CitationLink? Link)> factItems = [];
        IReadOnlyList<NewCitationFact> facts = bundle.Facts ?? [];
        for (int index = 0; index < facts.Count; index++)
        {
            NewCitationFact item = facts[index];
            FactPlan plan;
            bool created = item.Type is not null;
            factLinks.TryGetValue(index, out CitationLink? factLink);

            // An item whose stored link was removed or made in the browser, one about a name that stands for nobody, and one that
            // points at a skipped item is skipped whole and keeps its position.
            SkippedRow? skipped = LinkReason(factLink)
                ?? NameReason((item.Participants ?? []).Select(p => p.Name))
                ?? (item.SameAs is { } target && skippedRefs.TryGetValue(target, out SkippedRow? targetRow) ? targetRow : null);
            if (skipped is not null)
            {
                SkipFact(index, item, skipped);
                continue;
            }

            if (factLink is not null)
            {
                SkippedRow? editedName = EditedNameReason((item.Participants ?? []).Select(p => p.Name));
                FactPlan? storedPlan = await StoredFactPlanAsync(factLink, item, index, PersonOf, editedName is not null, plans, plansByTarget, plansByRef, edits, ct);
                if (storedPlan is null)
                {
                    SkipFact(index, item, editedName!);
                    continue;
                }

                plan = storedPlan;
                ApplyUnlessEdited(plan, edits, () => ApplyGiven(plan, item, factLink.CreatedTarget));
            }
            else if (created)
            {
                List<RecordRef> people = item.Participants!.Select(p => PersonOf(p.Name)).ToList();
                if (item.Type == Vocabulary.Marriage && people[0] == people[1])
                {
                    throw new BatchRejectedException("invalid_participants", $"Fact {index} is a marriage, so its two spouses must be different people.");
                }

                int order = item.Order ?? await NextOrderAsync(db, people[0], item.Type!, highestOrder, ct);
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
                plan = item.SameAs is { } sameAs ? plansByRef[sameAs] : await ExistingFactPlanAsync(item.FactId!.Value, plans, plansByTarget, edits, ct);
                ApplyUnlessEdited(plan, edits, () => FillBlanks(plan, item));
            }

            if (item.Ref is not null)
            {
                plansByRef[item.Ref] = plan;
            }

            factItems.Add((index, plan, item, created, factLink));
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
                        null, plan.Target, plan.People[position], plan.Participants[position].Role, plan.Participants[position].RoleAsWritten));
                }
            }
            else if (plan.Changed)
            {
                operations.Add(new UpdateFactOperation(
                    null, plan.Target, plan.Details.Value, plan.Details.DateAsWritten, plan.Details.PlaceAsWritten, plan.Details.Date, plan.Details.Place));
            }
        }

        List<(int Position, RecordRef Target, NewCitationRelationship Item, bool Created, CitationLink? Link)> relationshipItems = [];
        List<(string Kind, RecordRef From, RecordRef To, RecordRef Target)> relationships = [];
        IReadOnlyList<NewCitationRelationship> bundleRelationships = bundle.Relationships ?? [];
        for (int index = 0; index < bundleRelationships.Count; index++)
        {
            NewCitationRelationship item = bundleRelationships[index];
            relationshipLinks.TryGetValue(index, out CitationLink? relationshipLink);
            SkippedRow? skipped = LinkReason(relationshipLink) ?? NameReason([item.From, item.To]);
            if (skipped is not null)
            {
                edits.Skip(skipped);
                edits.SkippedRelationships.Add(index);
                continue;
            }

            RecordRef from = PersonOf(item.From);
            RecordRef to = PersonOf(item.To);
            if (from == to)
            {
                throw new BatchRejectedException("invalid_participants", $"Relationship {index} joins one person to themself.");
            }

            if (relationshipLink is not null)
            {
                SkippedRow? editedName = EditedNameReason([item.From, item.To]);
                Relationship? stored = await CheckStoredRelationshipAsync(relationshipLink, item, from, to, editedName is not null, ct);
                if (stored is null)
                {
                    edits.Skip(editedName!);
                    edits.SkippedRelationships.Add(index);
                    continue;
                }

                if (relationshipLink.CreatedTarget)
                {
                    string relationshipType = item.RelationshipType ?? stored.RelationshipType;
                    string? status = item.Status ?? stored.Status;
                    if (relationshipType != stored.RelationshipType || status != stored.Status)
                    {
                        await edits.LoadAsync(BatchExecutor.RelationshipRecordType, [stored.Id], ct);
                        if (edits.Edited(BatchExecutor.RelationshipRecordType, stored.Id))
                        {
                            edits.Skip(new SkippedRow(BatchExecutor.RelationshipRecordType, stored.Id, HandEdits.EditedByHand));
                        }
                        else
                        {
                            operations.Add(new UpdateRelationshipOperation(null, new RecordRef(stored.Id, null), relationshipType, status));
                        }
                    }
                }

                RecordRef storedReference = new(stored.Id, null);
                if (!relationships.Any(r => r.Target == storedReference))
                {
                    relationships.Add((item.Kind, from, to, storedReference));
                }

                relationshipItems.Add((index, storedReference, item, false, relationshipLink));
                continue;
            }

            RecordRef? target = relationships
                .Where(r => r.Kind == item.Kind && SamePair(item.Kind, r.From, r.To, from, to))
                .Select(r => (RecordRef?)r.Target)
                .FirstOrDefault();
            target ??= await ExistingRelationshipAsync(db, item.Kind, from, to, ct);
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

            relationshipItems.Add((index, target!.Value, item, created, null));
        }

        void AddLink(int position, RecordRef? fact, RecordRef? relationship, string? quote, string? note, bool created, CitationLink? link)
        {
            if (link is null)
            {
                operations.Add(new CreateCitationLinkOperation(null, citation, position, fact, relationship, quote, note, created));
            }
            else if (link.Quote != quote || link.Note != note)
            {
                if (edits.Edited(BatchExecutor.CitationLinkRecordType, link.Id))
                {
                    edits.Skip(new SkippedRow(BatchExecutor.CitationLinkRecordType, link.Id, HandEdits.EditedByHand));
                }
                else
                {
                    operations.Add(new UpdateCitationLinkOperation(null, new RecordRef(link.Id, null), quote, note));
                }
            }
        }

        foreach ((int position, FactPlan plan, NewCitationFact item, bool created, CitationLink? link) in factItems)
        {
            AddLink(position, plan.Target, null, item.Quote, item.Note, created, link);
        }

        foreach ((int position, RecordRef target, NewCitationRelationship item, bool created, CitationLink? link) in relationshipItems)
        {
            AddLink(position, null, target, item.Quote, item.Note, created, link);
        }
    }

    // Applies what an item gives to a fact's working values. A fact edited in the browser keeps its values: the change is
    // undone, and the fact is listed when the item would have made one.
    private static void ApplyUnlessEdited(FactPlan plan, HandEdits edits, Action apply)
    {
        if (!plan.Edited)
        {
            apply();
            return;
        }

        FactDetails before = plan.Details;
        bool changed = plan.Changed;
        apply();
        bool differs = plan.Details != before;
        plan.Restore(before, changed);
        if (differs)
        {
            edits.Skip(new SkippedRow(BatchExecutor.FactRecordType, plan.Target.Id!.Value, HandEdits.EditedByHand));
        }
    }

    // A pointing item fills what the fact leaves blank, a date or a place with its as-written text together, and changes nothing else.
    private static void FillBlanks(FactPlan plan, NewCitationFact item)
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
    private static void ApplyGiven(FactPlan plan, NewCitationFact item, bool createdByCitation)
    {
        if (!createdByCitation)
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
    // Null when the people differ and one of the item's names was linked to its person in the browser: the item is then skipped, not refused.
    private async Task<FactPlan?> StoredFactPlanAsync(
        CitationLink link,
        NewCitationFact item,
        int index,
        Func<string, RecordRef> personOf,
        bool aboutAnEditedName,
        List<FactPlan> plans,
        Dictionary<RecordRef, FactPlan> plansByTarget,
        Dictionary<string, FactPlan> plansByRef,
        HandEdits edits,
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
            bool samePeople = givenPersonIds.Count == stored.Count
                && givenPersonIds.All(id => id is not null)
                && givenPersonIds.Select(id => id!.Value).Order().SequenceEqual(stored.Order());
            if (item.Type == fact.Type && !samePeople && aboutAnEditedName)
            {
                return null;
            }

            same = item.Type == fact.Type && samePeople;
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
                $"Fact {index} is not the fact this citation stored at that position. A bundle loaded again keeps its facts in the same order; add new ones at the end.");
        }

        return await ExistingFactPlanAsync(factId, plans, plansByTarget, edits, ct);
    }

    // The relationship a stored link cites, once the item is shown to be that relationship: the same kind and the same two people,
    // a couple in either order.
    // Null when the people differ and one of the item's names was linked to its person in the browser: the item is then skipped, not refused.
    private async Task<Relationship?> CheckStoredRelationshipAsync(
        CitationLink link, NewCitationRelationship item, RecordRef from, RecordRef to, bool aboutAnEditedName, CancellationToken ct)
    {
        Guid relationshipId = link.RelationshipId!.Value;
        Relationship relationship = await db.Relationships.AsNoTracking().FirstOrDefaultAsync(r => r.Id == relationshipId, ct)
            ?? throw new BatchRejectedException("relationship_mismatch", "The relationship stored at this position no longer exists.");
        bool samePair = SamePair<Guid?>(item.Kind, relationship.FromPersonId, relationship.ToPersonId, from.Id, to.Id);
        if (relationship.Kind == item.Kind && !samePair && aboutAnEditedName)
        {
            return null;
        }

        if (relationship.Kind != item.Kind || !samePair)
        {
            throw new BatchRejectedException(
                "relationship_mismatch",
                "A relationship is not the one this citation stored at that position. A bundle loaded again keeps its relationships in the same order; add new ones at the end.");
        }

        return relationship;
    }

    private async Task<FactPlan> ExistingFactPlanAsync(Guid factId, List<FactPlan> plans, Dictionary<RecordRef, FactPlan> plansByTarget, HandEdits edits, CancellationToken ct)
    {
        RecordRef target = new(factId, null);
        if (plansByTarget.TryGetValue(target, out FactPlan? known))
        {
            return known;
        }

        Fact fact = await db.Facts.AsNoTracking().FirstOrDefaultAsync(f => f.Id == factId, ct)
            ?? throw new BatchRejectedException("record_not_found", $"The fact {factId} does not exist in this tree.");
        await edits.LoadAsync(BatchExecutor.FactRecordType, [factId], ct);
        FactPlan plan = new(target, false, FactDetails.Of(fact)) { Type = fact.Type, Edited = edits.Edited(BatchExecutor.FactRecordType, factId) };
        plans.Add(plan);
        plansByTarget[target] = plan;
        return plan;
    }

    // One more than the highest order among the live facts of the type the person takes part in, counting the bundle's own; 0 when there are none.
    internal static async Task<int> NextOrderAsync(KapwaDbContext db, RecordRef person, string type, Dictionary<(RecordRef Person, string Type), int> inBundle, CancellationToken ct)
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
    internal static bool SamePair<T>(string kind, T from, T to, T otherFrom, T otherTo)
    {
        EqualityComparer<T> equal = EqualityComparer<T>.Default;
        return (equal.Equals(from, otherFrom) && equal.Equals(to, otherTo))
            || (kind == Vocabulary.Couple && equal.Equals(from, otherTo) && equal.Equals(to, otherFrom));
    }

    // The position of the next name added to a citation: one above the highest any name of it has, deleted names included.
    internal static async Task<int> NextNamePositionAsync(KapwaDbContext db, Guid citationId, CancellationToken ct) =>
        (await db.CitationNames.IgnoreQueryFilters().Where(e => e.CitationId == citationId).Select(e => (int?)e.Position).MaxAsync(ct)) + 1 ?? 0;

    // One above the highest position any link of the group has on the citation, deleted links included; fact links and relationship links are numbered apart.
    internal static async Task<int> NextLinkPositionAsync(KapwaDbContext db, Guid citationId, bool fact, CancellationToken ct)
    {
        IQueryable<CitationLink> links = db.CitationLinks.IgnoreQueryFilters().Where(l => l.CitationId == citationId);
        links = fact ? links.Where(l => l.FactId != null) : links.Where(l => l.RelationshipId != null);
        return (await links.Select(l => (int?)l.Position).MaxAsync(ct)) + 1 ?? 0;
    }

    // The live relationship of the kind between the two people: a couple in either direction; the lowest order, then the earliest ID.
    // The query states the rule of SamePair in a form the database can run; the two change together.
    internal static async Task<RecordRef?> ExistingRelationshipAsync(KapwaDbContext db, string kind, RecordRef from, RecordRef to, CancellationToken ct)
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

    // Built from the database, so a re-run sees the persons the names are linked to now. A name or a citation link made in the browser,
    // and an item this load skipped whole, are left out: they appear only under skipped.
    private async Task<SourceBundleResult> ResultAsync(SourceBundle bundle, Guid? batchId, Guid citationId, bool created, HandEdits edits, CancellationToken ct)
    {
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => (Guid?)c.SourceId).FirstOrDefaultAsync(ct)
            ?? throw ReplayedCitationGone();
        IReadOnlyList<NewCitationName> names = bundle.Names;
        (Dictionary<int, CitationName> nameRows, Dictionary<int, CitationLink> factLinks, Dictionary<int, CitationLink> relationshipLinks) = await StoredCitationRowsAsync(citationId, withDeleted: false, ct);
        await LoadCitationEditsAsync(edits, nameRows, factLinks, relationshipLinks, ct);
        return new SourceBundleResult(
            batchId,
            sourceId,
            citationId,
            created,
            names.Select((n, index) => (Name: n, Index: index))
                .Where(item => nameRows.TryGetValue(item.Index, out CitationName? row) && !edits.Made(BatchExecutor.CitationNameRecordType, row.Id))
                .Select(item => new CitationNameId(item.Name.Ref, nameRows[item.Index].Id, nameRows[item.Index].PersonId))
                .ToList(),
            Enumerable.Range(0, bundle.Facts?.Count ?? 0)
                .Where(i => factLinks.TryGetValue(i, out CitationLink? link) && !edits.SkippedFacts.Contains(i) && !edits.Made(BatchExecutor.CitationLinkRecordType, link.Id))
                .Select(i => new CitationFactId(factLinks[i].FactId!.Value, factLinks[i].Id, factLinks[i].CreatedTarget))
                .ToList(),
            Enumerable.Range(0, bundle.Relationships?.Count ?? 0)
                .Where(i => relationshipLinks.TryGetValue(i, out CitationLink? link) && !edits.SkippedRelationships.Contains(i) && !edits.Made(BatchExecutor.CitationLinkRecordType, link.Id))
                .Select(i => new CitationRelationshipId(relationshipLinks[i].RelationshipId!.Value, relationshipLinks[i].Id, relationshipLinks[i].CreatedTarget))
                .ToList(),
            edits.Skipped);
    }

    // The audit history of a citation's stored names and citation links, and of the facts and relationships the links point at.
    private static async Task LoadCitationEditsAsync(
        HandEdits edits,
        Dictionary<int, CitationName> nameRows,
        Dictionary<int, CitationLink> factLinks,
        Dictionary<int, CitationLink> relationshipLinks,
        CancellationToken ct)
    {
        List<CitationLink> links = [.. factLinks.Values, .. relationshipLinks.Values];
        await edits.LoadAsync(BatchExecutor.CitationNameRecordType, nameRows.Values.Select(n => n.Id), ct);
        await edits.LoadAsync(BatchExecutor.CitationLinkRecordType, links.Select(l => l.Id), ct);
        await edits.LoadAsync(BatchExecutor.FactRecordType, factLinks.Values.Select(l => l.FactId!.Value), ct);
        await edits.LoadAsync(BatchExecutor.RelationshipRecordType, relationshipLinks.Values.Select(l => l.RelationshipId!.Value), ct);
    }

    // A citation's stored names by position, and its citation links by position: those to a fact and those to a relationship are numbered separately.
    // With deleted rows read too, a live row wins a position over a deleted one.
    private async Task<(Dictionary<int, CitationName> Names, Dictionary<int, CitationLink> FactLinks, Dictionary<int, CitationLink> RelationshipLinks)> StoredCitationRowsAsync(
        Guid citationId, bool withDeleted, CancellationToken ct)
    {
        IQueryable<CitationName> nameSet = withDeleted ? db.CitationNames.IgnoreQueryFilters([QueryFilterNames.SoftDelete]) : db.CitationNames;
        IQueryable<CitationLink> linkSet = withDeleted ? db.CitationLinks.IgnoreQueryFilters([QueryFilterNames.SoftDelete]) : db.CitationLinks;
        List<CitationName> names = await nameSet.AsNoTracking().Where(n => n.CitationId == citationId).OrderBy(n => n.DeletedAt != null).ThenBy(n => n.Id).ToListAsync(ct);
        List<CitationLink> links = await linkSet.AsNoTracking().Where(l => l.CitationId == citationId).OrderBy(l => l.DeletedAt != null).ThenBy(l => l.Id).ToListAsync(ct);
        return (
            ByPosition(names, n => n.Position),
            ByPosition(links.Where(l => l.FactId is not null), l => l.Position),
            ByPosition(links.Where(l => l.RelationshipId is not null), l => l.Position));
    }

    // The row at each position: the first of the rows as given, should two share one.
    private static Dictionary<int, T> ByPosition<T>(IEnumerable<T> rows, Func<T, int> position) =>
        rows.GroupBy(position).ToDictionary(g => g.Key, g => g.First());
}
