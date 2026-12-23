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

        (Guid fromPersonId, Guid toPersonId) = await ResolveTwoPersonsAsync(
            fromPerson, toPerson, "invalid_relationship", "A relationship needs two different persons.", ct);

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

    // Puts a relationship on a parent and a child, at this place among the child's relationships.
    public async Task MoveRelationshipAsync(Guid relationshipId, Guid from, Guid to, int order, CancellationToken ct)
    {
        RequireRun();
        CheckNotNegative(order, "The order");

        Relationship relationship = await LoadAsync<Relationship>(relationshipId, ct);
        (relationship.FromPersonId, relationship.ToPersonId) = await ResolveTwoPersonsAsync(
            from, to, "invalid_relationship", "A relationship needs two different persons.", ct);
        relationship.Order = order;
        MarkUpdated(relationship);
        await db.SaveChangesAsync(ct);
    }

    // The two ends of a record that joins two people, each an existing person, refusing the same person at both ends with the code given.
    private async Task<(Guid From, Guid To)> ResolveTwoPersonsAsync(Guid fromPerson, Guid toPerson, string code, string message, CancellationToken ct)
    {
        Guid fromPersonId = await ResolveAsync<Person>(fromPerson, ct);
        Guid toPersonId = await ResolveAsync<Person>(toPerson, ct);
        if (fromPersonId == toPersonId)
        {
            throw new WriteRejectedException(code, message);
        }

        return (fromPersonId, toPersonId);
    }

    // A relationship's type and its status, which may be left out.
    private static void CheckRelationshipValues(string relationshipType, string? status)
    {
        CheckMember(relationshipType, Vocabulary.RelationshipTypes, "invalid_value", "The relationship type");
        CheckOptionalMember(status, Vocabulary.RelationshipStatuses, "invalid_value", "The relationship status");
    }
}
