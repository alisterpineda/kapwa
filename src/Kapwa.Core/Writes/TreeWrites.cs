using Kapwa.Core.Dates;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

// The writes to tree records, one method for each: each checks its input and the records it names, writes inside the
// run that is open and saves, so a later write's checks read this one's rows. Called outside a run, a method throws.
public partial class TreeWrites(KapwaDbContext db, WriteRun run, TimeProvider clock)
{
    private void RequireRun()
    {
        if (!run.Active)
        {
            throw new InvalidOperationException("A tree write needs a write run.");
        }
    }

    internal static void CheckText(string? value, int max)
    {
        if (value is not null && (value.Length > max || value.Contains('\0')))
        {
            throw new WriteRejectedException(
                "invalid_text",
                $"Text holds at most {max} characters and no NUL character.");
        }
    }

    private static ParsedDate? CheckDate(string? date)
    {
        if (date is null)
        {
            return null;
        }

        if (date.Length > TextLimits.Short || !DateParser.TryParse(date, out ParsedDate parsed))
        {
            throw new WriteRejectedException("invalid_date", $"The date must be {DateParser.Grammar}.");
        }

        return parsed;
    }

    private static void SetDate(IDated row, string? date)
    {
        ParsedDate? parsed = CheckDate(date);
        row.Date = date;
        row.SortDate = parsed?.SortDate;
        row.SortDateEnd = parsed?.SortDateEnd;
        row.DateQualifier = parsed?.Qualifier;
        row.Calendar = Vocabulary.Gregorian;
    }

    internal static void CheckRequiredText(string? value, int max, string message)
    {
        CheckText(value, max);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new WriteRejectedException("invalid_text", message);
        }
    }

    internal static void CheckMember(string value, IReadOnlyList<string> terms, string code, string what)
    {
        if (!terms.Contains(value))
        {
            throw new WriteRejectedException(code, $"{what} must be one of: {string.Join(", ", terms)}.");
        }
    }

    // Checks a value that may be left out: null passes, anything else must be one of the terms.
    internal static void CheckOptionalMember(string? value, IReadOnlyList<string> terms, string code, string what)
    {
        if (value is not null)
        {
            CheckMember(value, terms, code, what);
        }
    }

    private static void CheckNotNegative(int value, string what)
    {
        if (value < 0)
        {
            throw new WriteRejectedException("invalid_value", $"{what} must not be negative.");
        }
    }

    private static void CheckSha256(string sha256)
    {
        if (sha256 is not { Length: 64 } || !sha256.All(char.IsAsciiHexDigitLower))
        {
            throw new WriteRejectedException("invalid_media", "The hash must be 64 lowercase hex digits.");
        }
    }

    // The ID of a record the run's caller names, which must exist.
    private async Task<Guid> ResolveAsync<T>(Guid id, CancellationToken ct)
        where T : TreeRecord
    {
        if (!await db.Set<T>().AnyAsync(e => e.Id == id, ct))
        {
            // A merged record's ID stays in the hands of whoever read it before the merge: they are told where it went
            // rather than written there unasked.
            if (typeof(T) == typeof(Place) && await ReadQueries.MergedPlaceAsync(db, id, ct) is { } keptPlaceId)
            {
                throw PlaceMerged(id, keptPlaceId);
            }

            if (typeof(T) == typeof(Person))
            {
                await RefuseMergedPersonAsync(id, ct);
            }

            throw new WriteRejectedException("record_not_found", $"The {RecordTypes.For(typeof(T))} does not exist.");
        }

        return id;
    }

    // The refusal of a write that names a merged place, telling the caller the place it was merged into.
    internal static WriteRejectedException PlaceMerged(Guid id, Guid keptId) =>
        new("place_merged", $"The place {id} was merged into {keptId}. Use {keptId}.");

    // Refuses the ID of a merged person, telling the caller the person they were merged into; any other ID passes.
    internal async Task RefuseMergedPersonAsync(Guid personId, CancellationToken ct)
    {
        if (await ReadQueries.MergedPersonAsync(db, personId, ct) is { } keptId)
        {
            throw new WriteRejectedException("person_merged", $"The person {personId} was merged into {keptId}. Use {keptId}.");
        }
    }

    // The row an update names, loaded tracked.
    private async Task<T> LoadAsync<T>(Guid id, CancellationToken ct)
        where T : TreeRecord
    {
        await ResolveAsync<T>(id, ct);
        return await db.Set<T>().SingleAsync(e => e.Id == id, ct);
    }

    // Marks the row changed, so it is saved, its version raised and an audit row written even when no value changed.
    private void MarkUpdated(TreeRecord row) => db.Update(row);
}
