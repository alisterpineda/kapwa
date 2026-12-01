using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private const string IdentityLinkRecordType = "identity_link";
    private const string SupportLinkRecordType = "support_link";

    private static void ValidateLinks(BatchOperation operation)
    {
        switch (operation)
        {
            case CreateIdentityLinkOperation link:
                CheckMember(link.Confidence, Vocabulary.Confidences, "invalid_value", "The confidence");
                CheckText(link.Reasoning, TextLimits.Long);
                break;
            case CreateSupportLinkOperation support:
                CheckMember(support.TargetType, Vocabulary.SupportTargetTypes, "invalid_value", "The support target type");
                CheckMember(support.Stance, Vocabulary.Stances, "invalid_value", "The stance");
                CheckText(support.Note, TextLimits.Long);
                break;
            case CreateExternalIdOperation externalId:
                CheckMember(externalId.RecordType, [PersonRecordType, CitationRecordType], "invalid_value", "The external ID's record type");
                CheckExternalId(externalId.System, externalId.Value);
                break;
        }
    }

    private async Task<Applied> ApplyLinkAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        switch (operation)
        {
            case CreateIdentityLinkOperation create:
                {
                    Guid recordPersonId = await ResolveAsync<RecordPerson>(create.RecordPerson, state, ct);
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    if (await db.IdentityLinks.AnyAsync(l => l.RecordPersonId == recordPersonId && l.Status == Vocabulary.Asserted, ct))
                    {
                        throw AlreadyLinked();
                    }

                    IdentityLink link = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = clock.GetUtcNow(),
                        RecordPersonId = recordPersonId,
                        PersonId = personId,
                        Confidence = create.Confidence,
                        Reasoning = create.Reasoning,
                        Status = Vocabulary.Asserted,
                    };
                    db.IdentityLinks.Add(link);
                    return new Applied(
                        AuditOperationType.Link,
                        IdentityLinkRecordType,
                        link.Id,
                        1,
                        null,
                        JsonSerializer.Serialize(new { recordPersonId, personId, confidence = link.Confidence, reasoning = link.Reasoning, status = link.Status }));
                }

            case CreateSupportLinkOperation create:
                return await ApplySupportLinkAsync(create, state, ct);

            case CreateExternalIdOperation create:
                {
                    Guid recordId = create.RecordType == PersonRecordType
                        ? await ResolveAsync<Person>(create.Record, state, ct)
                        : await ResolveAsync<Citation>(create.Record, state, ct);
                    if (await db.ExternalIds.AnyAsync(e => e.System == create.System && e.Value == create.Value, ct))
                    {
                        throw ExternalIdExists();
                    }

                    ExternalId externalId = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = clock.GetUtcNow(),
                        RecordType = create.RecordType,
                        RecordId = recordId,
                        System = create.System,
                        Value = create.Value,
                    };
                    db.ExternalIds.Add(externalId);
                    return Created(ExternalIdRecordType, externalId.Id, new { recordType = externalId.RecordType, recordId, system = externalId.System, value = externalId.Value });
                }

            default:
                throw new BatchRejectedException("unknown_operation", "The operation type is not supported.");
        }
    }

    private async Task<Applied> ApplySupportLinkAsync(CreateSupportLinkOperation create, BatchState state, CancellationToken ct)
    {
        Guid claimId = await ResolveAsync<Claim>(create.Claim, state, ct);
        bool isFact = create.TargetType == Vocabulary.Fact;
        Guid targetId = isFact
            ? await ResolveAsync<Fact>(create.Target, state, ct)
            : await ResolveAsync<Relationship>(create.Target, state, ct);

        Claim claim = await db.Claims.SingleAsync(c => c.Id == claimId, ct);
        List<ClaimParticipant> participants = await db.ClaimParticipants.Where(p => p.ClaimId == claimId).ToListAsync(ct);
        List<(string Role, Guid PersonId)> resolved = new(participants.Count);
        foreach (ClaimParticipant participant in participants)
        {
            resolved.Add((participant.Role, await LinkedPersonAsync(db, participant.RecordPersonId, ct)));
        }

        if (isFact)
        {
            Fact fact = await db.Facts.SingleAsync(f => f.Id == targetId, ct);
            List<FactParticipant> held = await db.FactParticipants.Where(p => p.FactId == targetId).ToListAsync(ct);
            if (fact.Type != claim.Type || !resolved.All(r => held.Any(h => h.PersonId == r.PersonId && h.Role == r.Role)))
            {
                throw new BatchRejectedException("support_inconsistent", "The claim's participants do not match the fact's type and participants.");
            }
        }
        else
        {
            Relationship relationship = await db.Relationships.SingleAsync(r => r.Id == targetId, ct);
            bool consistent = claim.Type switch
            {
                Vocabulary.ParentChild => relationship.Kind == Vocabulary.ParentChild
                    && resolved.Any(r => r.Role == Vocabulary.Parent && r.PersonId == relationship.FromPersonId)
                    && resolved.Any(r => r.Role == Vocabulary.Child && r.PersonId == relationship.ToPersonId),
                Vocabulary.Couple => relationship.Kind == Vocabulary.Couple
                    && resolved.Count == 2
                    && resolved.All(r => r.Role == Vocabulary.Spouse)
                    && resolved.Any(r => r.PersonId == relationship.FromPersonId)
                    && resolved.Any(r => r.PersonId == relationship.ToPersonId),
                _ => false,
            };
            if (!consistent)
            {
                throw new BatchRejectedException("support_inconsistent", "The claim's participants do not match the relationship's kind and persons.");
            }
        }

        if (await db.SupportLinks.AnyAsync(l => l.ClaimId == claimId && l.TargetType == create.TargetType && l.TargetId == targetId, ct))
        {
            throw SupportExists();
        }

        SupportLink link = new()
        {
            TreeId = state.TreeId,
            CreatedAt = clock.GetUtcNow(),
            ClaimId = claimId,
            TargetType = create.TargetType,
            TargetId = targetId,
            Stance = create.Stance,
            Note = create.Note,
        };
        db.SupportLinks.Add(link);
        return new Applied(
            AuditOperationType.Link,
            SupportLinkRecordType,
            link.Id,
            1,
            null,
            JsonSerializer.Serialize(new { claimId, targetType = link.TargetType, targetId, stance = link.Stance, note = link.Note }));
    }

    // The person a record-person stands for: the one its live asserted identity link names.
    internal static async Task<Guid> LinkedPersonAsync(KapwaDbContext db, Guid recordPersonId, CancellationToken ct)
    {
        Guid? personId = await db.IdentityLinks
            .Where(l => l.RecordPersonId == recordPersonId && l.Status == Vocabulary.Asserted)
            .Select(l => (Guid?)l.PersonId)
            .FirstOrDefaultAsync(ct);
        return personId
            ?? throw new BatchRejectedException(
                "participant_not_linked",
                $"The record-person {recordPersonId} has no asserted identity link.");
    }

    // The live asserted identity link of each of the record-persons that has one.
    internal static async Task<Dictionary<Guid, IdentityLink>> AssertedLinksAsync(KapwaDbContext db, IReadOnlyCollection<Guid> recordPersonIds, CancellationToken ct) =>
        (await db.IdentityLinks.AsNoTracking()
            .Where(l => recordPersonIds.Contains(l.RecordPersonId) && l.Status == Vocabulary.Asserted)
            .OrderBy(l => l.Id)
            .ToListAsync(ct))
            .GroupBy(l => l.RecordPersonId)
            .ToDictionary(g => g.Key, g => g.First());

    // An external ID's system and value, checked as the operation that creates it checks them.
    internal static void CheckExternalId(string system, string? value)
    {
        CheckMember(system, Vocabulary.ExternalIdSystems, "invalid_value", "The external ID system");
        CheckRequiredText(value, TextLimits.Short, "An external ID needs a value.");
    }

    private static BatchRejectedException AlreadyLinked() =>
        new("already_linked", "The record-person already has an asserted identity link.");

    private static BatchRejectedException ExternalIdExists() =>
        new("external_id_exists", "The tree already has an external ID with this system and value.");

    private static BatchRejectedException RepositoryExists() =>
        new("repository_exists", "The tree already has a repository with this name.");

    private static BatchRejectedException MediaExists() =>
        new("media_exists", "The citation already holds this image.");

    private static BatchRejectedException SupportExists() =>
        new("support_exists", "The claim already supports this target.");
}