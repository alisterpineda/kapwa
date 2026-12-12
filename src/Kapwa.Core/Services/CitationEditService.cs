using Kapwa.Core.Conclusions;
using Kapwa.Core.Evidence;
using Kapwa.Core.Links;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class CitationEditService(TreeWriter writer, TreeWrites writes, ConclusionService conclusions, KapwaDbContext db)
{
    private const string SourceRef = "source";
    private const string CitationRef = "citation";
    private const string CitationNameRef = "citationName";
    private const string PersonRef = "person";
    private const string PersonNameRef = "personName";
    private const string FactRef = "fact";
    private const string RelationshipRef = "relationship";
    private const string LinkRef = "citationLink";

    // Adds the steps that make the citation under the key CitationRef: under the existing source,
    // or under a new one, which lists the holdings it is given.
    internal static async Task<PlanId> AddCitationAsync(
        KapwaDbContext db, TreeWrites writes, Guid? sourceId, NewSource? newSource, NewCitation citation, WritePlan plan, CancellationToken ct)
    {
        if (citation is null || (sourceId is null) == (newSource is null))
        {
            throw new WriteRejectedException("invalid_value", "Give either an existing source or a new source, with the citation, not both and not neither.");
        }

        if (citation.Repositories?.Any(r => r?.Id is not null) == true)
        {
            throw new WriteRejectedException("invalid_value", "A new citation has no stored repositories.");
        }

        PlanId source;
        Dictionary<RepositoryKey, PlanId> holdingsByRepository = [];
        if (newSource is not null)
        {
            plan.Add(async ct => plan.Ids[SourceRef] = await writes.CreateSourceAsync(newSource.Title, newSource.Notes, newSource.DateAsWritten, newSource.Date, ct));
            source = new PlanId(null, SourceRef);
            await HoldingOperations.AddAsync(db, source, newSource.Holdings, false, plan, writes, ct, holdingsByRepository);
        }
        else
        {
            source = new PlanId(sourceId, null);
        }

        plan.Add(async ct => plan.Ids[CitationRef] = await writes.CreateCitationAsync(source.Resolve(plan), citation.Locator, citation.Notes, citation.Date, ct));
        PlanId reference = new(null, CitationRef);
        await CitationHoldingOperations.AddAsync(db, source, reference, null, citation.Repositories, holdingsByRepository, null, plan, writes, ct);

        return reference;
    }

    // The citation and the source a plan holding the steps of AddCitationAsync made or used.
    internal static async Task<(Guid CitationId, Guid SourceId)> CreatedCitationAsync(KapwaDbContext db, WritePlan plan, CancellationToken ct)
    {
        Guid citationId = plan.Ids[CitationRef];
        Guid sourceId = await db.Citations.AsNoTracking().Where(c => c.Id == citationId).Select(c => c.SourceId).SingleAsync(ct);
        return (citationId, sourceId);
    }

    public async Task<AddedCitationName> AddNameAsync(Actor actor, Guid citationId, string nameAsWritten, string? notes, PersonChoice? person, CancellationToken ct)
    {
        WritePlan plan = new();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                PlanId? personRef = await AddPersonChoiceAsync(person, plan, ct);
                int position = await EvidenceService.NextNamePositionAsync(db, citationId, ct);
                plan.Add(async ct => plan.Ids[CitationNameRef] = await writes.CreateCitationNameAsync(
                    citationId, position, nameAsWritten, notes, personRef?.Resolve(plan), ct));

                await plan.RunAsync(ct);
            },
            ct);
        return new AddedCitationName(plan.Ids[CitationNameRef], PersonIdOf(plan, person));
    }

    public async Task<AddedCitedConclusion> AddFactAsync(Actor actor, Guid citationId, NewCitedFact cited, CancellationToken ct)
    {
        if (cited is null || (cited.Fact is null) == (cited.FactId is null))
        {
            throw new WriteRejectedException("invalid_value", "Give either a new fact or the ID of a fact already in the tree, not both and not neither.");
        }

        WritePlan plan = new();
        bool created = cited.Fact is not null;
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                PlanId fact;
                if (cited.Fact is { } newFact)
                {
                    ConclusionService.CheckParticipants(newFact);
                    int order = newFact.Order
                        ?? await EvidenceService.NextOrderAsync(db, new PlanId(newFact.Participants[0].PersonId, null), newFact.Type, [], ct);
                    fact = new PlanId(null, FactRef);
                    ConclusionService.AddFact(plan, writes, newFact, FactRef, order);
                }
                else
                {
                    fact = new PlanId(cited.FactId, null);
                }

                int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: true, ct);
                plan.Add(async ct => plan.Ids[LinkRef] = await writes.CreateCitationLinkAsync(citationId, position, fact.Resolve(plan), null, created, ct));
                await plan.RunAsync(ct);
            },
            ct);
        return new AddedCitedConclusion(cited.FactId ?? plan.Ids[FactRef], plan.Ids[LinkRef], created);
    }

    public async Task<AddedCitedConclusion> AddRelationshipAsync(Actor actor, Guid citationId, NewCitedRelationship cited, CancellationToken ct)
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

        WritePlan plan = new();
        PlanId? existing = null;
        await writer.RunAsync(
            actor,
            async ct =>
            {
                await RequireCitationAsync(citationId, ct);
                PlanId from = new(cited.FromPersonId, null);
                PlanId to = new(cited.ToPersonId, null);
                existing = await EvidenceService.ExistingRelationshipAsync(db, from, to, ct);
                PlanId relationship = existing ?? new PlanId(null, RelationshipRef);
                bool createdRelationship = existing is null;
                if (createdRelationship)
                {
                    plan.Add(async ct => plan.Ids[RelationshipRef] = await writes.CreateRelationshipAsync(
                        cited.FromPersonId,
                        cited.ToPersonId,
                        cited.RelationshipType ?? Vocabulary.DefaultRelationshipType,
                        cited.Status ?? Vocabulary.DefaultRelationshipStatus,
                        0,
                        null,
                        ct));
                }

                int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact: false, ct);
                plan.Add(async ct => plan.Ids[LinkRef] = await writes.CreateCitationLinkAsync(
                    citationId, position, null, relationship.Resolve(plan), createdRelationship, ct));
                await plan.RunAsync(ct);
            },
            ct);
        return new AddedCitedConclusion(existing?.Id ?? plan.Ids[RelationshipRef], plan.Ids[LinkRef], existing is null);
    }

    public async Task UpdateNameAsync(Actor actor, Guid citationNameId, string nameAsWritten, string? notes, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.UpdateCitationNameAsync(citationNameId, nameAsWritten, notes, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    public async Task DeleteNameAsync(Actor actor, Guid citationNameId, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.DeleteAsync(RecordTypes.CitationName, citationNameId, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    public async Task<Guid> LinkNameAsync(Actor actor, Guid citationNameId, PersonChoice person, CancellationToken ct)
    {
        WritePlan plan = new();
        await writer.RunAsync(
            actor,
            async ct =>
            {
                PlanId personRef = await AddPersonChoiceAsync(person, plan, ct)
                    ?? throw PersonChoiceRefused();
                plan.Add(ct => writes.LinkCitationNameAsync(citationNameId, personRef.Resolve(plan), ct));

                await plan.RunAsync(ct);
            },
            ct);
        return PersonIdOf(plan, person) ?? throw new InvalidOperationException("The link names no person.");
    }

    public async Task UnlinkNameAsync(Actor actor, Guid citationNameId, CancellationToken ct)
    {
        WritePlan plan = new();
        plan.Add(ct => writes.UnlinkCitationNameAsync(citationNameId, ct));
        await writer.RunAsync(actor, plan.RunAsync, ct);
    }

    private async Task RequireCitationAsync(Guid citationId, CancellationToken ct)
    {
        if (!await db.Citations.AnyAsync(c => c.Id == citationId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The citation does not exist.");
        }
    }

    // Adds the steps that make a new person, when the choice is one, and returns the person;
    // null when there is no choice. A choice must hold exactly one of an existing person and a new one.
    private async Task<PlanId?> AddPersonChoiceAsync(PersonChoice? choice, WritePlan plan, CancellationToken ct)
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
            conclusions.AddPerson(plan, newPerson, PersonRef, PersonNameRef);
            return new PlanId(null, PersonRef);
        }

        Guid personId = choice.PersonId!.Value;
        if (!await db.Persons.AnyAsync(p => p.Id == personId, ct))
        {
            throw new WriteRejectedException("record_not_found", "The person does not exist.");
        }

        return new PlanId(personId, null);
    }

    private static WriteRejectedException PersonChoiceRefused() =>
        new("invalid_value", "Give either an existing person or a new person, not both and not neither.");

    private static Guid? PersonIdOf(WritePlan plan, PersonChoice? choice) =>
        choice is null ? null : choice.PersonId ?? plan.Ids[PersonRef];
}

public sealed record AddedCitationName(Guid Id, Guid? PersonId);

public sealed record AddedCitedConclusion(Guid TargetId, Guid CitationLinkId, bool Created);