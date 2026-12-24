using Kapwa.Core.Issues;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Lives;

// Brings the stored lives in line with the tree. The whole tree is worked out again, since one date can reach any number of
// relatives, and only the rows that changed are written.
public static class PersonLifeRefresh
{
    // At startup, for a tree last written by a version that worked lives out another way, or not at all.
    public static async Task RunAsync(KapwaDbContext db, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        await RecordLocks.LockTreeWritesAsync(db, ct);
        await SaveAsync(db, ct);
        await transaction.CommitAsync(ct);
    }

    // Inside a transaction that holds the tree write lock.
    internal static async Task SaveAsync(KapwaDbContext db, CancellationToken ct)
    {
        // Not tracked, since nearly every row stays as it is.
        Dictionary<Guid, PersonLife> stored = await db.PersonLives.AsNoTracking().ToDictionaryAsync(l => l.PersonId, ct);
        foreach (PersonLife life in await DeriveAsync(db, ct))
        {
            if (!stored.Remove(life.PersonId, out PersonLife? row))
            {
                db.Add(life);
            }
            else if (!Same(row, life))
            {
                db.Update(life);
            }
        }

        db.RemoveRange(stored.Values);
        await db.SaveChangesAsync(ct);

        // Let go, so that a later run in this scope can write the same rows again.
        foreach (EntityEntry<PersonLife> entry in db.ChangeTracker.Entries<PersonLife>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private static bool Same(PersonLife a, PersonLife b) =>
        (a.DeathReason, a.DiedBy, a.BornBy, a.BornByReason, a.BornByYear) == (b.DeathReason, b.DiedBy, b.BornBy, b.BornByReason, b.BornByYear);

    private static async Task<List<PersonLife>> DeriveAsync(KapwaDbContext db, CancellationToken ct)
    {
        Dictionary<Guid, string> sexes = await db.Persons.AsNoTracking()
            .Select(p => new { p.Id, p.Sex })
            .ToDictionaryAsync(p => p.Id, p => p.Sex, ct);
        var facts = await ReadQueries.OwnFactParticipants(db)
            .Join(db.Facts, p => p.FactId, f => f.Id, (p, f) => new { p.PersonId, f.Type, f.Date })
            .ToListAsync(ct);
        List<ParentTie> ties = await db.Relationships.AsNoTracking()
            .Where(r => r.RelationshipType == Vocabulary.Birth && r.Status == null)
            .Select(r => new ParentTie(r.Id, r.FromPersonId, r.ToPersonId))
            .ToListAsync(ct);
        return PersonLives.Derive(sexes, facts.ToLookup(f => f.PersonId, f => LifeFact.Of(f.Type, f.Date)), ties);
    }
}
