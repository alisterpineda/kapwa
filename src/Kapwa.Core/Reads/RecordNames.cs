using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Reads;

// A record as the reader may see it, and those asked for that lead to it.
internal sealed record NamedRecord(NamedRecordView View, IReadOnlyList<RecordRef> From);

// Names records with a page for a reader, whatever has become of them since their IDs were kept.
internal static class RecordNames
{
    // The records as the reader may see them, in the order given and each once. A merged person or place is the one kept, a
    // masked person has their masked name and no dates, and a record that is not there for the reader is left out. The rules
    // come from ReadAudience, which also has the context leave out what the reader is not shown.
    //
    // With includeDeleted, a deleted record is named too, by what it was called when it was deleted, and one merged into it is
    // that record. It is for a reader who reads everything, since nobody works out whether a deleted person is living.
    public static async Task<IReadOnlyList<NamedRecord>> ForAsync(
        KapwaDbContext db, AudienceRules rules, IEnumerable<RecordRef> records, CancellationToken ct, bool includeDeleted = false)
    {
        RecordRef[] asked = [.. records.Distinct()];
        Dictionary<RecordRef, RecordRef> kept = await KeptAsync(db, asked, ct, includeDeleted);
        Guid[] ids = [.. kept.Values.Select(r => r.Id).Distinct()];
        IQueryable<Citation> shown = ReadQueries.ShownCitations(db);
        IQueryable<PageRecord> pages = PageRecords.Of(db);
        if (includeDeleted)
        {
            pages = pages.IgnoreQueryFilters([QueryFilterNames.SoftDelete]);
        }

        Dictionary<RecordRef, PageRecord> found = await pages
            .Where(r => ids.Contains(r.Id) && (r.Type != RecordTypes.Citation || shown.Any(c => c.Id == r.Id)))
            .ToDictionaryAsync(r => new RecordRef(r.Type, r.Id), ct);
        Dictionary<Guid, RelatedPersonView> people = await ReadQueries.RelatedPeopleAsync(
            db, found.Values.Where(r => r is { Type: RecordTypes.Person, IsDeleted: false }).Select(r => r.Id), ct);
        Dictionary<Guid, string?> deletedNames = await DeletedNamesAsync(
            db, [.. found.Values.Where(r => r is { Type: RecordTypes.Person, IsDeleted: true }).Select(r => r.Id)], ct);
        Dictionary<Guid, string?> states = await db.Memos.AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.State, ct);

        return
        [
            .. asked.GroupBy(r => kept[r])
                .Where(g => found.ContainsKey(g.Key))
                .Select(g => new NamedRecord(View(g.Key), [.. g])),
        ];

        NamedRecordView View(RecordRef record)
        {
            if (people.TryGetValue(record.Id, out RelatedPersonView? person))
            {
                RelatedPersonView seen = MaskingReadProjection.MaskRelated(rules, person);
                return new NamedRecordView(record.Type, record.Id, seen.Life, null, false, new UntrustedRecordName(seen.Untrusted.NameAsWritten, null));
            }

            PageRecord page = found[record];
            string? title = deletedNames.GetValueOrDefault(record.Id) ?? page.Title;
            return new NamedRecordView(
                record.Type, record.Id, null, states.GetValueOrDefault(record.Id), page.IsDeleted, new UntrustedRecordName(title, page.Locator));
        }
    }

    // What a person was called before a save that took their names from them: the first, by its order, of the names the save's
    // audit rows say were theirs.
    public static string? NameBefore(IEnumerable<AuditEntry> rows, Guid personId) =>
        rows.Where(r => r is { RecordType: RecordTypes.PersonName, Before: not null })
            .Where(r => AuditValues.Read(r.Before!, nameof(PersonName.PersonId)).GetGuid() == personId)
            .OrderBy(r => AuditValues.Read(r.Before!, nameof(PersonName.Order)).GetInt32())
            .ThenBy(r => r.RecordId)
            .Select(r => AuditValues.Read(r.Before!, nameof(PersonName.NameAsWritten)).GetString())
            .FirstOrDefault();

    // The names went in the save that deleted the person, whose audit rows still hold them.
    private static async Task<Dictionary<Guid, string?>> DeletedNamesAsync(KapwaDbContext db, Guid[] personIds, CancellationToken ct)
    {
        if (personIds.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, Guid> deletedIn = await db.AuditEntries.AsNoTracking()
            .Where(a => a.RecordType == RecordTypes.Person && a.OperationType == AuditOperationType.Delete && personIds.Contains(a.RecordId))
            .ToDictionaryAsync(a => a.RecordId, a => a.BatchId, ct);
        Guid[] batchIds = [.. deletedIn.Values.Distinct()];
        ILookup<Guid, AuditEntry> names = (await db.AuditEntries.AsNoTracking()
                .Where(a => batchIds.Contains(a.BatchId) && a.RecordType == RecordTypes.PersonName)
                .ToListAsync(ct))
            .ToLookup(a => a.BatchId);
        return deletedIn.ToDictionary(d => d.Key, d => NameBefore(names[d.Value], d.Key));
    }

    // Each record with the one it leads to: the one kept for a merged person or place, and itself for any other, also when it
    // is no longer there. One merged into a record deleted since leads to itself, or with orDeleted to that record.
    public static async Task<Dictionary<RecordRef, RecordRef>> KeptAsync(
        KapwaDbContext db, IEnumerable<RecordRef> records, CancellationToken ct, bool orDeleted = false)
    {
        Dictionary<RecordRef, RecordRef> kept = records.Distinct().ToDictionary(r => r);
        Guid[] ids = [.. kept.Keys.Select(r => r.Id)];
        HashSet<Guid> live =
        [
            .. await db.Persons.Where(p => ids.Contains(p.Id)).Select(p => p.Id)
                .Concat(db.Places.Where(p => ids.Contains(p.Id)).Select(p => p.Id))
                .ToListAsync(ct),
        ];
        foreach (RecordRef record in kept.Keys.Where(r => !live.Contains(r.Id)).ToList())
        {
            Guid? into = record.Type switch
            {
                RecordTypes.Person => await ReadQueries.MergedPersonAsync(db, record.Id, ct, orDeleted),
                RecordTypes.Place => await ReadQueries.MergedPlaceAsync(db, record.Id, ct, orDeleted),
                _ => null,
            };
            kept[record] = record with { Id = into ?? record.Id };
        }

        return kept;
    }
}
