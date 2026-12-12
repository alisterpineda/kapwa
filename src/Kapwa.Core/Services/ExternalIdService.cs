using System.Text.Json;

using Kapwa.Core.Conclusions;
using Kapwa.Core.ExternalIds;
using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class ExternalIdService(KapwaDbContext db, TreeWriter writer, TreeWrites writes, ConclusionService conclusions)
{
    public async Task<FindOrCreatePersonResult> FindOrCreatePersonAsync(
        Actor actor, NewExternalId externalId, NewPerson person, CancellationToken ct)
    {
        if (externalId is null || person is null)
        {
            throw new WriteRejectedException("invalid_value", "An external ID and a person are required.");
        }

        // The lookup below uses the external ID, so it is checked first as the batch would check it.
        TreeWrites.CheckExternalId(externalId.System, externalId.Value);

        (Guid? batchId, (Guid personId, bool created)) = await writer.RunAsync(
            actor,
            async ct =>
            {
                if (await FindPersonAsync(db, externalId, ct) is { } existingId)
                {
                    return (existingId, false);
                }

                (Guid madeId, _) = await conclusions.AddPersonAsync(person, ct);
                await writes.CreateExternalIdAsync(RecordTypes.Person, madeId, externalId.System, externalId.Value, ct);
                return (madeId, true);
            },
            ct);

        return created
            ? new FindOrCreatePersonResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), personId, true)
            : new FindOrCreatePersonResult(null, personId, false);
    }

    // The person that carries the external ID, or null when nothing carries it. Refused when another kind of record carries it.
    internal static async Task<Guid?> FindPersonAsync(KapwaDbContext db, NewExternalId externalId, CancellationToken ct)
    {
        ExternalId? existing = await db.ExternalIds.AsNoTracking()
            .FirstOrDefaultAsync(e => e.System == externalId.System && e.Value == externalId.Value, ct);
        if (existing is null)
        {
            return null;
        }

        return existing.RecordType == RecordTypes.Person
            ? existing.RecordId
            : throw new WriteRejectedException("external_id_exists", "The external ID belongs to a record that is not a person.");
    }
}