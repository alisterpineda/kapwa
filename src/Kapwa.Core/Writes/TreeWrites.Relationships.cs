using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreateRelationshipAsync(
        Guid fromPerson, Guid toPerson, string relationshipType, string? status, int order, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckRelationshipValues(relationshipType, status);
        CheckNotNegative(order, "The order");
        CheckText(notes, TextLimits.Notes);

        Guid fromPersonId = await ResolveAsync<Person>(fromPerson, ct);
        Guid toPersonId = await ResolveAsync<Person>(toPerson, ct);
        if (fromPersonId == toPersonId)
        {
            throw new WriteRejectedException("invalid_relationship", "A relationship needs two different persons.");
        }

        Relationship relationship = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FromPersonId = fromPersonId,
            ToPersonId = toPersonId,
            RelationshipType = relationshipType,
            Status = status,
            Order = order,
            Notes = notes,
        };
        db.Relationships.Add(relationship);
        await db.SaveChangesAsync(ct);
        return relationship.Id;
    }

    public async Task UpdateRelationshipAsync(Guid relationshipId, string relationshipType, string? status, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(notes, TextLimits.Notes);

        Relationship relationship = await LoadAsync<Relationship>(relationshipId, ct);
        CheckRelationshipValues(relationshipType, status);
        relationship.RelationshipType = relationshipType;
        relationship.Status = status;
        relationship.Notes = notes;
        MarkUpdated(relationship);
        await db.SaveChangesAsync(ct);
    }

    // A relationship's type and its status, which may be left out.
    private static void CheckRelationshipValues(string relationshipType, string? status)
    {
        CheckMember(relationshipType, Vocabulary.RelationshipTypes, "invalid_value", "The relationship type");
        if (status is not null)
        {
            CheckMember(status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
        }
    }
}
