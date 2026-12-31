using Kapwa.Core.Writes;

namespace Kapwa.Core.Reads;

// One record with a page and what it is called: a citation by its source's title with where in the source it sits beside it,
// and a person by nothing here, since names are read apart.
internal sealed class PageRecord
{
    public required string Type { get; init; }

    public required Guid Id { get; init; }

    public required bool IsPrivate { get; init; }

    // Whether the record was deleted, which only a query that lifts the soft-delete filter reads.
    public required bool IsDeleted { get; init; }

    public required string? Title { get; init; }

    public required string? Locator { get; init; }
}

// Every kind of record with a page, read in one query.
internal static class PageRecords
{
    public static IQueryable<PageRecord> Of(KapwaDbContext db) =>
        RecordTypes.WithPage.Select(type => Of(db, type)).Aggregate((all, more) => all.Concat(more));

    private static IQueryable<PageRecord> Of(KapwaDbContext db, string type) => type switch
    {
        RecordTypes.Person => db.Persons.Select(p => new PageRecord { Type = type, Id = p.Id, IsPrivate = false, IsDeleted = p.DeletedAt != null, Title = null, Locator = null }),
        RecordTypes.Place => db.Places.Select(p => new PageRecord { Type = type, Id = p.Id, IsPrivate = false, IsDeleted = p.DeletedAt != null, Title = p.Name, Locator = null }),
        RecordTypes.Repository => db.Repositories.Select(r => new PageRecord { Type = type, Id = r.Id, IsPrivate = false, IsDeleted = r.DeletedAt != null, Title = r.Name, Locator = null }),
        RecordTypes.Source => db.Sources.Select(s => new PageRecord { Type = type, Id = s.Id, IsPrivate = s.IsPrivate, IsDeleted = s.DeletedAt != null, Title = s.Title, Locator = null }),
        RecordTypes.Citation => db.Citations.Select(c => new PageRecord
        {
            Type = type,
            Id = c.Id,
            IsPrivate = c.IsPrivate,
            IsDeleted = c.DeletedAt != null,
            Title = db.Sources.Where(s => s.Id == c.SourceId).Select(s => s.Title).FirstOrDefault(),
            Locator = c.Locator,
        }),
        RecordTypes.Memo => db.Memos.Select(m => new PageRecord { Type = type, Id = m.Id, IsPrivate = m.IsPrivate, IsDeleted = m.DeletedAt != null, Title = m.Title, Locator = null }),
        _ => throw new InvalidOperationException($"No records are read for the pages of the type {type}."),
    };
}
