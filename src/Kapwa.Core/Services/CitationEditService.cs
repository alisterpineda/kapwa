using Kapwa.Core.Evidence;
using Kapwa.Core.Links;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class CitationEditService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    // Writes the citation under the existing source, or under a new one, which lists the holdings it is given, with the
    // citation's copies. Answers the IDs of the citation and its source.
    internal static async Task<(Guid CitationId, Guid SourceId)> AddCitationAsync(
        KapwaDbContext db, TreeWrites writes, Guid? sourceId, NewSource? newSource, NewCitation citation, CancellationToken ct)
    {
        if (citation is null || (sourceId is null) == (newSource is null))
        {
            throw new WriteRejectedException("invalid_value", "Give either an existing source or a new source, with the citation, not both and not neither.");
        }

        if (citation.Repositories?.Any(r => r?.Id is not null) == true)
        {
            throw new WriteRejectedException("invalid_value", "A new citation has no stored repositories.");
        }

        Guid source;
        IReadOnlyDictionary<RepositoryKey, Guid> holdingsByRepository = new Dictionary<RepositoryKey, Guid>();
        if (newSource is not null)
        {
            (source, holdingsByRepository) = await AddSourceAsync(db, writes, newSource, ct);
        }
        else
        {
            source = sourceId!.Value;
        }

        Guid citationId = await writes.CreateCitationAsync(source, CitationSaveService.ValuesOf(citation), ct);
        await writes.SetCitationTranslationsAsync(citationId, CitationSaveService.TranslationsOf(citation), ct);

        await CitationHoldingOperations.AddAsync(db, source, citationId, null, citation.Repositories, holdingsByRepository, writes, ct);
        return (citationId, source);
    }

    // Writes a new source with the holdings it is given. Answers its ID and its holdings by repository.
    internal static async Task<(Guid SourceId, Dictionary<RepositoryKey, Guid> HoldingsByRepository)> AddSourceAsync(
        KapwaDbContext db, TreeWrites writes, NewSource newSource, CancellationToken ct)
    {
        Dictionary<RepositoryKey, Guid> holdingsByRepository = [];
        Guid source = await writes.CreateSourceAsync(new(newSource.Title, newSource.Notes, newSource.Date, newSource.IsPrivate ?? false), ct);
        await HoldingOperations.AddAsync(db, source, newSource.Holdings, false, writes, ct, holdingsByRepository);
        return (source, holdingsByRepository);
    }

    public async Task<AddedCitationName> AddNameAsync(Actor actor, Guid citationId, string nameAsWritten, string? notes, string? role, PersonChoice? person, CancellationToken ct)
    {
        (_, AddedCitationName added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                Guid? personId = await AddPersonChoiceAsync(person, ct);
                int position = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
                Guid nameId = await writes.CreateCitationNameAsync(citationId, position, nameAsWritten, notes, role, personId, ct);
                return new AddedCitationName(nameId, personId);
            },
            ct);
        return added;
    }

    public async Task<AddedCitationLink> AddFactAsync(Actor actor, Guid citationId, NewCitedFact cited, CancellationToken ct)
    {
        if (cited is null || (cited.Fact is null) == (cited.FactId is null))
        {
            throw new WriteRejectedException("invalid_value", "Give either a new fact or the ID of a fact already in the tree, not both and not neither.");
        }

        bool created = cited.Fact is not null;
        (_, AddedCitationLink added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                Guid factId;
                if (cited.Fact is { } newFact)
                {
                    FactService.CheckParticipants(newFact);
                    int order = newFact.Order
                        ?? await EvidenceService.NextOrderAsync(db, newFact.Participants[0].PersonId, newFact.Type, [], ct);
                    factId = await FactService.AddFactAsync(writes, newFact, order, ct);
                }
                else
                {
                    factId = cited.FactId!.Value;
                }

                int position = await EvidenceService.NextLinkPositionAsync(db, citationId, LinkTarget.Fact, ct);
                Guid linkId = await writes.CreateCitationLinkAsync(citationId, position, factId, null, created, ct);
                return new AddedCitationLink(factId, linkId, created);
            },
            ct);
        return added;
    }

    public async Task<AddedCitationLink> AddRelationshipAsync(Actor actor, Guid citationId, NewCitedRelationship cited, CancellationToken ct)
    {
        if (cited is null)
        {
            throw new WriteRejectedException("invalid_value", "The relationship is missing.");
        }

        EvidenceService.CheckRelationshipKind(cited.Kind);

        if (cited.FromPersonId == cited.ToPersonId)
        {
            throw new WriteRejectedException("invalid_participants", "A relationship joins two different people.");
        }

        (_, AddedCitationLink added) = await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                Guid? existing = await EvidenceService.ExistingRelationshipAsync(db, cited.FromPersonId, cited.ToPersonId, ct);
                Guid relationshipId = existing ?? await writes.CreateRelationshipAsync(
                    cited.FromPersonId,
                    cited.ToPersonId,
                    cited.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                    cited.Status,
                    0,
                    null,
                    ct);
                bool createdRelationship = existing is null;
                int position = await EvidenceService.NextLinkPositionAsync(db, citationId, LinkTarget.Relationship, ct);
                Guid linkId = await writes.CreateCitationLinkAsync(citationId, position, null, relationshipId, createdRelationship, ct);
                return new AddedCitationLink(relationshipId, linkId, createdRelationship);
            },
            ct);
        return added;
    }

    public async Task UpdateNameAsync(Actor actor, Guid citationNameId, string nameAsWritten, string? notes, string? role, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.UpdateCitationNameAsync(citationNameId, nameAsWritten, notes, role, ct), ct);

    public async Task DeleteNameAsync(Actor actor, Guid citationNameId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.CitationName, citationNameId, ct), ct);

    public async Task<Guid> LinkNameAsync(Actor actor, Guid citationNameId, PersonChoice person, CancellationToken ct)
    {
        (_, Guid personId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid personId = await AddPersonChoiceAsync(person, ct) ?? throw PersonChoiceRefused();
                await writes.LinkCitationNameAsync(citationNameId, personId, ct);
                return personId;
            },
            ct);
        return personId;
    }

    public async Task UnlinkNameAsync(Actor actor, Guid citationNameId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.UnlinkCitationNameAsync(citationNameId, ct), ct);

    private async Task RequireCitationAsync(Guid citationId, CancellationToken ct)
    {
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The citation does not exist.");
        }
    }

    // The person a choice names: a new one is written first. Null when there is no choice. A choice must hold exactly one
    // of an existing person and a new one.
    private async Task<Guid?> AddPersonChoiceAsync(PersonChoice? choice, CancellationToken ct)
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
            return (await PersonEditService.AddPersonAsync(writes, newPerson, ct)).PersonId;
        }

        Guid personId = choice.PersonId!.Value;
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The person does not exist.");
        }

        return personId;
    }

    public async Task DeleteCitationLinkAsync(Actor actor, Guid linkId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.CitationLink, linkId, ct), ct);

    private static WriteRejectedException PersonChoiceRefused() =>
        new("invalid_value", "Give either an existing person or a new person, not both and not neither.");
}

public sealed record AddedCitationName(Guid Id, Guid? PersonId);

public sealed record AddedCitationLink(Guid TargetId, Guid CitationLinkId, bool Created);