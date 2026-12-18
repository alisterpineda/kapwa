using Kapwa.Core;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Api;

// Stops an older Kapwa from running on a database a newer one has migrated. Migrating such a database does
// nothing, so without this the older code would read and write tables it does not know the shape of.
public static class NewerDatabase
{
    public static async Task RefuseAsync(KapwaDbContext db, CancellationToken cancellationToken = default)
    {
        HashSet<string> defined = [.. db.Database.GetMigrations()];
        List<string> unknown =
            [.. (await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Where(m => !defined.Contains(m))];
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException(
                $"This database was migrated by a newer Kapwa: it holds migrations this build does not define ({string.Join(", ", unknown)}). "
                + "Start the newer build, or restore the backup made before the upgrade.");
        }
    }
}
