using Kapwa.Core.Evidence;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class SourceService(TreeWriter writer, TreeWrites writes, KapwaDbContext db)
{
    private const string SourceRef = "source";

    // Makes a source on its own, with no citation, and returns its ID.
    public async Task<Guid> CreateAsync(Actor actor, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        Guid sourceId = Guid.Empty;
        await writer.RunAsync(
            actor,
            async ct =>
            {
                WritePlan plan = new();
                plan.Add(async ct => plan.Ids[SourceRef] = await writes.CreateSourceAsync(source.Title, source.Notes, source.DateAsWritten, source.Date, ct));
                await HoldingOperations.AddAsync(db, new PlanId(null, SourceRef), source.Holdings, false, plan, writes, ct);
                await plan.RunAsync(ct);
                sourceId = plan.Ids[SourceRef];
            },
            ct);
        return sourceId;
    }

    // Saves the source's title, date and notes, and, when the source gives holdings, makes its holdings match them.
    public async Task UpdateAsync(Actor actor, Guid sourceId, NewSource source, CancellationToken ct)
    {
        RequireBody(source);
        await writer.RunAsync(
            actor,
            async ct =>
            {
                if (!await db.Sources.AsNoTracking().AnyAsync(s => s.Id == sourceId, ct))
                {
                    throw new WriteRejectedException("record_not_found", "The source does not exist.");
                }

                PlanId reference = new(sourceId, null);
                WritePlan plan = new();
                plan.Add(ct => writes.UpdateSourceAsync(sourceId, source.Title, source.Notes, source.DateAsWritten, source.Date, ct));
                await HoldingOperations.AddAsync(db, reference, source.Holdings, true, plan, writes, ct);
                await plan.RunAsync(ct);
            },
            ct);
    }

    private static void RequireBody(NewSource? source)
    {
        if (source is null)
        {
            throw new WriteRejectedException("invalid_value", "Give the source.");
        }
    }
}