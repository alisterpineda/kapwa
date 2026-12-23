using Kapwa.Core.Model;

namespace Kapwa.Core.Writes;

public partial class TreeWrites
{
    public async Task<Guid> CreateAssociationAsync(
        Guid fromPerson, Guid toPerson, string role, int order, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckMember(role, Vocabulary.AssociationRoles, "invalid_value", "The association role");
        CheckNotNegative(order, "The order");
        CheckText(notes, TextLimits.Notes);

        (Guid fromPersonId, Guid toPersonId) = await ResolveTwoPersonsAsync(
            fromPerson, toPerson, "invalid_association", "An association needs two different persons.", ct);

        Association association = new()
        {
            CreatedAt = clock.GetUtcNow(),
            FromPersonId = fromPersonId,
            ToPersonId = toPersonId,
            Role = role,
            Order = order,
            Notes = notes,
        };
        db.Associations.Add(association);
        await db.SaveChangesAsync(ct);
        return association.Id;
    }

    public async Task UpdateAssociationAsync(Guid associationId, string role, string? notes, CancellationToken ct)
    {
        RequireRun();
        CheckText(notes, TextLimits.Notes);

        Association association = await LoadAsync<Association>(associationId, ct);
        CheckMember(role, Vocabulary.AssociationRoles, "invalid_value", "The association role");
        association.Role = role;
        association.Notes = notes;
        MarkUpdated(association);
        await db.SaveChangesAsync(ct);
    }

    public async Task MoveAssociationAsync(Guid associationId, Guid from, Guid to, CancellationToken ct)
    {
        RequireRun();

        Association association = await LoadAsync<Association>(associationId, ct);
        (association.FromPersonId, association.ToPersonId) = await ResolveTwoPersonsAsync(
            from, to, "invalid_association", "An association needs two different persons.", ct);
        MarkUpdated(association);
        await db.SaveChangesAsync(ct);
    }
}
