using System.Text.Json;

using Kapwa.Core.Batches;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class PromoteService(KapwaDbContext db, TreeService trees, BatchExecutor executor)
{
    private const string ConclusionRef = "conclusion";
    private const string SupportRef = "support";

    public async Task<PromoteClaimResult> PromoteClaimAsync(
        Actor actor, Guid treeId, Guid claimId, Guid? targetId, string? relationshipType, string? note, Guid? placeId, string? idempotencyKey, CancellationToken ct)
    {
        BatchExecutor.RequireWrite(actor);

        await trees.RequireAsync(actor, treeId, ct);

        string fingerprint = JsonSerializer.Serialize(new { treeId, claimId, targetId, relationshipType, placeId, note });
        if (await executor.FindReplayAsync(actor, idempotencyKey, fingerprint, ct) is { } stored)
        {
            Claim? replayed = await db.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claimId, ct);
            return Created(stored, replayed is not null && IsRelationshipClaim(replayed) ? Vocabulary.Relationship : Vocabulary.Fact, targetId);
        }

        Claim claim = await db.Claims.AsNoTracking().FirstOrDefaultAsync(c => c.Id == claimId, ct)
            ?? throw new BatchRejectedException("claim_not_found", "No such claim.");
        List<ClaimParticipant> participants = await db.ClaimParticipants.AsNoTracking()
            .Where(p => p.ClaimId == claimId)
            .OrderBy(p => p.Position)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);

        Dictionary<Guid, Guid> persons = [];
        foreach (ClaimParticipant participant in participants)
        {
            persons[participant.Id] = await BatchExecutor.LinkedPersonAsync(db, participant.RecordPersonId, ct);
        }

        bool isCouple = claim.Type == Vocabulary.Couple;
        bool isRelationship = IsRelationshipClaim(claim);
        if (relationshipType is not null && !isRelationship)
        {
            throw new BatchRejectedException("invalid_argument", "A relationship type applies only to a parent_child or couple claim.");
        }

        if (relationshipType is not null)
        {
            BatchExecutor.CheckMember(relationshipType, Vocabulary.RelationshipTypesOf(claim.Type), "invalid_value", "The relationship type");
        }

        if (relationshipType is not null && targetId is not null)
        {
            throw new BatchRejectedException("invalid_argument", "A relationship type applies only when the promotion creates the relationship, not with a targetId.");
        }

        if (placeId is not null && (isRelationship || targetId is not null))
        {
            throw new BatchRejectedException("invalid_argument", "A place applies only when the promotion creates a fact, not to a relationship and not with a targetId.");
        }

        string kind = isRelationship ? Vocabulary.Relationship : Vocabulary.Fact;
        if (targetId is null)
        {
            // The claim already supports a conclusion: return the earliest one instead of making another.
            SupportLink? supported = await db.SupportLinks.AsNoTracking()
                .Where(s => s.ClaimId == claimId && s.Stance == Vocabulary.Supports && s.TargetType == kind)
                .OrderBy(s => s.Id)
                .FirstOrDefaultAsync(ct);
            if (supported is not null)
            {
                return new PromoteClaimResult(null, kind, supported.TargetId, supported.Id, false);
            }
        }

        List<BatchOperation> operations = [];
        RecordRef conclusion;
        if (targetId is { } existing)
        {
            bool found = isRelationship
                ? await db.Relationships.AnyAsync(r => r.Id == existing, ct)
                : await db.Facts.AnyAsync(f => f.Id == existing, ct);
            if (!found)
            {
                throw new BatchRejectedException("target_not_found", "No such target.");
            }

            conclusion = new RecordRef(existing, null);
        }
        else
        {
            conclusion = new RecordRef(null, ConclusionRef);
            if (isCouple)
            {
                Guid[] spouses = participants.Where(p => p.Role == Vocabulary.Spouse).Select(p => persons[p.Id]).ToArray();
                operations.Add(new CreateRelationshipOperation(
                    ConclusionRef,
                    Vocabulary.Couple,
                    new RecordRef(spouses[0], null),
                    new RecordRef(spouses[1], null),
                    relationshipType ?? Vocabulary.DefaultRelationshipType(Vocabulary.Couple),
                    Vocabulary.DefaultRelationshipStatus(Vocabulary.Couple)));
            }
            else if (isRelationship)
            {
                Guid Resolve(string role) => persons[participants.First(p => p.Role == role).Id];
                operations.Add(new CreateRelationshipOperation(
                    ConclusionRef,
                    Vocabulary.ParentChild,
                    new RecordRef(Resolve(Vocabulary.Parent), null),
                    new RecordRef(Resolve(Vocabulary.Child), null),
                    relationshipType ?? Vocabulary.DefaultRelationshipType(Vocabulary.ParentChild),
                    Vocabulary.DefaultRelationshipStatus(Vocabulary.ParentChild)));
            }
            else
            {
                // Two record-persons of a marriage can be linked to one person, which would marry that person to themselves.
                ParticipantRules.RequirePrincipals(
                    participants, p => p.IsPrincipal, p => p.Role, p => persons[p.Id], claim.Type, "The fact this claim would become");

                operations.Add(new CreateFactOperation(ConclusionRef, claim.Type, claim.Value, claim.DateAsWritten, claim.PlaceAsWritten, claim.Date, placeId is { } place ? new RecordRef(place, null) : null));
                foreach (ClaimParticipant participant in participants)
                {
                    operations.Add(new CreateFactParticipantOperation(
                        null, conclusion, new RecordRef(persons[participant.Id], null), participant.Role, participant.RoleAsWritten, participant.IsPrincipal));
                }
            }
        }

        operations.Add(new CreateSupportLinkOperation(SupportRef, new RecordRef(claimId, null), kind, conclusion, Vocabulary.Supports, note));

        BatchResult batch = await executor.ExecuteAsync(actor, new BatchRequest(treeId, operations, idempotencyKey, fingerprint), ct);
        return Created(batch, kind, targetId);
    }

    private static bool IsRelationshipClaim(Claim claim) => claim.Type == Vocabulary.ParentChild || claim.Type == Vocabulary.Couple;

    private static PromoteClaimResult Created(BatchResult batch, string kind, Guid? targetId)
    {
        Guid IdOf(string reference) => batch.Results.First(r => r.Ref == reference).RecordId;
        return new PromoteClaimResult(batch.BatchId, kind, targetId ?? IdOf(ConclusionRef), IdOf(SupportRef), targetId is null);
    }
}