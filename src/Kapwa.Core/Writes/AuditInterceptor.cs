using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Kapwa.Core.Writes;

// Writes one audit row for each tree record a save creates or changes, in the same save, and refuses a tree write made
// outside a write run. Rows added here are saved by the call that raised the event.
internal sealed class AuditInterceptor(WriteRun run, TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Audit(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Audit(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Audit(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();
        List<EntityEntry<TreeRecord>> changed = context.ChangeTracker.Entries<TreeRecord>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();
        if (changed.Count == 0)
        {
            return;
        }

        if (changed.Any(e => e.State == EntityState.Deleted))
        {
            throw new InvalidOperationException("Tree records are only soft-deleted.");
        }

        if (run.Actor is not { } actor)
        {
            throw new InvalidOperationException("Tree records are written only inside a write run.");
        }

        DateTimeOffset now = clock.GetUtcNow();
        foreach (EntityEntry<TreeRecord> change in changed)
        {
            if (change.State == EntityState.Modified)
            {
                PropertyEntry<TreeRecord, int> version = change.Property(e => e.Version);
                version.CurrentValue = version.OriginalValue + 1;
            }

            context.Add(new AuditEntry
            {
                ActorUserId = actor.UserId,
                ClientId = actor.ClientId,
                Timestamp = now,
                OperationType = OperationType(change),
                BatchId = run.BatchId,
                Sequence = run.NextSequence++,
                RecordType = RecordTypes.For(change.Metadata.ClrType),
                RecordId = change.Entity.Id,
                VersionAfter = change.Entity.Version,
                Before = change.State == EntityState.Added ? null : Values(change, p => p.OriginalValue),
                After = Values(change, p => p.CurrentValue),
            });
        }

        run.Wrote = true;
        run.ChangedTree |= changed.Any(e => e.Entity is not DismissedIssue);
        run.ChangedLives |= changed.Any(ChangesLives);
    }

    // Whether people's lives are worked out from what changed. Of a person that is only their sex and whether they are there.
    private static bool ChangesLives(EntityEntry<TreeRecord> change) =>
        change.Entity is Fact or FactParticipant or Relationship
        || (change.Entity is Person
            && (change.State == EntityState.Added
                || change.Property(e => e.DeletedAt).IsModified
                || change.Property(nameof(Person.Sex)).IsModified));

    private static AuditOperationType OperationType(EntityEntry<TreeRecord> change)
    {
        if (change.State == EntityState.Added)
        {
            return change.Entity is CitationLink ? AuditOperationType.Link : AuditOperationType.Create;
        }

        if (change.Entity is CitationName)
        {
            PropertyEntry person = change.Property(nameof(CitationName.PersonId));
            if (person.OriginalValue is null && person.CurrentValue is not null)
            {
                return AuditOperationType.Link;
            }

            if (person.OriginalValue is not null && person.CurrentValue is null)
            {
                return AuditOperationType.Unlink;
            }
        }

        PropertyEntry<TreeRecord, DateTimeOffset?> deletedAt = change.Property(e => e.DeletedAt);
        if (deletedAt.OriginalValue is null && deletedAt.CurrentValue is not null)
        {
            return change.Entity is Place { MergedIntoPlaceId: not null } or Person { MergedIntoPersonId: not null }
                ? AuditOperationType.Merge
                : AuditOperationType.Delete;
        }

        return AuditOperationType.Update;
    }

    // Every column of the row but its ID and version, under the property's camelCase name.
    private static string Values(EntityEntry change, Func<PropertyEntry, object?> value)
    {
        Dictionary<string, object?> values = [];
        foreach (PropertyEntry property in change.Properties)
        {
            string name = property.Metadata.Name;
            if (name is nameof(TreeRecord.Id) or nameof(TreeRecord.Version))
            {
                continue;
            }

            values[JsonNamingPolicy.CamelCase.ConvertName(name)] = value(property);
        }

        return JsonSerializer.Serialize(values);
    }
}
