using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

// Locks that make writers which check before they write run one at a time. Each is a Postgres advisory lock held to the
// end of the caller's transaction, so it must be taken inside one. A lock writes nothing: this is the one file outside
// the migrations that sends raw SQL.
public static class RecordLocks
{
    private const long UserCreationKey = 7_261_130_001;
    private const long TreeWritesKey = 7_261_130_005;

    // Held by everything that creates a user or gives one a sign-in.
    public static Task LockUserCreationAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({UserCreationKey})", ct);

    // Held by every write to tree records, from the start of its transaction to the end, so writes run one at a time
    // and each check reads the rows the write before it left.
    public static Task LockTreeWritesAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({TreeWritesKey})", ct);
}