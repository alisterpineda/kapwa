using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// What more than one read service needs to build its views the same way.
internal static class ReadQueries
{
    // Each person's first name as written, by the names' order; a person with no name has no entry.
    public static async Task<Dictionary<Guid, string?>> FirstNamesAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct)
    {
        List<PersonName> names = await db.PersonNames.AsNoTracking()
            .Where(n => personIds.Contains(n.PersonId))
            .OrderBy(n => n.Order)
            .ToListAsync(ct);
        return names.GroupBy(n => n.PersonId).ToDictionary(g => g.Key, g => (string?)g.First().NameAsWritten);
    }

    public static DateView? ViewDate(IDated row) =>
        row is { Date: { } date, SortDate: { } sortDate, DateQualifier: { } qualifier }
            ? new DateView(date, sortDate, row.SortDateEnd, qualifier, row.Calendar)
            : null;
}