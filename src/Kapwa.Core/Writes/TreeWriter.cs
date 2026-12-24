
using Kapwa.Core.Issues;
using Kapwa.Core.Lives;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Kapwa.Core.Writes;

// Runs a write to tree records: one transaction under the tree write lock, all or nothing, whose audit rows share one batch ID.
public sealed class TreeWriter(KapwaDbContext db, WriteRun run, IssueCheckLoop issueChecks)
{
    // Returns the run's batch ID, or null when the work saved no tree record. A run opened inside another joins it.
    public async Task<Guid?> RunAsync(Actor actor, Func<CancellationToken, Task> work, CancellationToken ct)
    {
        if (run.Active)
        {
            await work(ct);
            return run.BatchId;
        }

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Taken before any read or write, so the run's checks read the rows the run before it left.
            await RecordLocks.LockTreeWritesAsync(db, ct);
            run.Start(actor);

            await work(ct);
            await db.SaveChangesAsync(ct);
            await CheckNamesKeptAsync(ct);

            // In the same transaction, so no read sees a death or a birth without what it says of who is living.
            if (run.ChangedLives)
            {
                await PersonLifeRefresh.SaveAsync(db, ct);
            }

            await transaction.CommitAsync(ct);

            // Told only now, so the check this asks for reads what the run wrote.
            if (run.ChangedTree)
            {
                issueChecks.TreeChanged();
            }

            return run.Wrote ? run.BatchId : null;
        }
        catch (Exception)
        {
            db.ChangeTracker.Clear();
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // The failure that ended the run is the one to report; disposing the transaction discards it.
            }

            throw;
        }
        finally
        {
            run.Clear();
        }
    }

    // Runs the work as the method above does, and answers the run's batch ID with what the work returned.
    public async Task<(Guid? BatchId, T Value)> RunAsync<T>(Actor actor, Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        T value = default!;
        Guid? batchId = await RunAsync(actor, async ct => { value = await work(ct); }, ct);
        return (batchId, value);
    }

    // A person keeps one name: a run that removes a name of a person it does not also delete must leave them another.
    private async Task CheckNamesKeptAsync(CancellationToken ct)
    {
        foreach (Guid personId in run.PersonsWhoLostAName.Order())
        {
            if (await db.Persons.AsNoTracking().AnyAsync(p => p.Id == personId, ct)
                && !await db.PersonNames.AsNoTracking().AnyAsync(n => n.PersonId == personId, ct))
            {
                throw new WriteRejectedException("name_required", "A person must keep one name.");
            }
        }
    }
}
