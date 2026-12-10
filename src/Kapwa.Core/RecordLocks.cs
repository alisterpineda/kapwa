using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core;

// Locks that make writers which check before they write run one at a time. Each is a Postgres advisory lock held to the
// end of the caller's transaction, so it must be taken inside one. A lock writes nothing: this is the one file outside
// the migrations that sends raw SQL.
public static class RecordLocks
{
    private const long UserCreationKey = 7_261_130_001;
    private const long PlaceMovesKey = 7_261_130_002;
    private const long HoldingsKey = 7_261_130_003;
    private const long PlaceUsesKey = 7_261_130_004;
    private const int PersonNamesKey = 726_113;

    // Held by everything that creates a user or gives one a sign-in.
    public static Task LockUserCreationAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({UserCreationKey})", ct);

    // Held by everything that puts a place under a parent, so the walk up the parents that refuses a loop reads a chain no other move is changing.
    public static Task LockPlaceMovesAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PlaceMovesKey})", ct);

    // Held by everything that creates a holding or deletes a repository, so the check that a repository is unused and the write of a holding that names it do not interleave.
    public static Task LockHoldingsAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({HoldingsKey})", ct);

    // Held by everything that deletes a place or points a fact, a child place or a name at one, so the check that a place is unused and the write that would use it do not interleave.
    public static Task LockPlaceUsesAsync(KapwaDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PlaceUsesKey})", ct);

    // Held by everything that removes a name of the person, so the count of the names they keep is read after any other removal has committed.
    // Two persons may share a lock, which only makes their removals wait for each other.
    public static Task LockPersonNamesAsync(KapwaDbContext db, Guid personId, CancellationToken ct)
    {
        int person = BitConverter.ToInt32(personId.ToByteArray(), 12);
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({PersonNamesKey}, {person})", ct);
    }
}