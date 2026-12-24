using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// A place below another, with the direct child of that other place it is in: itself when it is a direct child.
internal sealed class PlaceBelow
{
    public Guid PlaceId { get; init; }

    public Guid ChildId { get; init; }
}

// Raw SQL because LINQ has no recursive query. It reads only and writes nothing.
internal static class PlaceBranches
{
    // Every live place below one, once. The model's query filters do not reach raw SQL, so it leaves out deleted places
    // itself; the last condition keeps a stored cycle from counting the place itself.
    public static IQueryable<PlaceBelow> Below(KapwaDbContext db, Guid placeId) =>
        db.Database.SqlQuery<PlaceBelow>($"""
            WITH RECURSIVE below AS (
                SELECT p."Id" AS "PlaceId", p."Id" AS "ChildId"
                FROM "Places" p
                WHERE p."ParentPlaceId" = {placeId} AND p."DeletedAt" IS NULL
                UNION
                SELECT p."Id", b."ChildId"
                FROM "Places" p
                JOIN below b ON p."ParentPlaceId" = b."PlaceId"
                WHERE p."DeletedAt" IS NULL AND p."Id" <> {placeId}
            )
            SELECT "PlaceId", "ChildId" FROM below
            """);
}
