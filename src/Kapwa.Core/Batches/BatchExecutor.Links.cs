using System.Text.Json;

using Kapwa.Core.Model;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Batches;

public partial class BatchExecutor
{
    private const string IdentityLinkRecordType = "identity_link";

    private static void ValidateLinks(BatchOperation operation)
    {
        if (operation is CreateIdentityLinkOperation link)
        {
            CheckMember(link.Confidence, Vocabulary.Confidences, "invalid_value", "The confidence");
            CheckText(link.Reasoning, TextLimits.Long);
        }
    }

    private async Task<Applied> ApplyLinkAsync(BatchOperation operation, BatchState state, CancellationToken ct)
    {
        switch (operation)
        {
            case CreateIdentityLinkOperation create:
                {
                    Guid recordPersonId = await ResolveAsync<RecordPerson>(create.RecordPerson, state, ct);
                    Guid personId = await ResolveAsync<Person>(create.Person, state, ct);
                    if (await db.IdentityLinks.AnyAsync(l => l.RecordPersonId == recordPersonId && l.Status == Vocabulary.Asserted, ct))
                    {
                        throw new BatchRejectedException("already_linked", "The record-person already has an asserted identity link.");
                    }

                    IdentityLink link = new()
                    {
                        TreeId = state.TreeId,
                        CreatedAt = clock.GetUtcNow(),
                        RecordPersonId = recordPersonId,
                        PersonId = personId,
                        Confidence = create.Confidence,
                        Reasoning = create.Reasoning,
                        Status = Vocabulary.Asserted,
                    };
                    db.IdentityLinks.Add(link);
                    return new Applied(
                        AuditOperationType.Link,
                        IdentityLinkRecordType,
                        link.Id,
                        1,
                        null,
                        JsonSerializer.Serialize(new { recordPersonId, personId, confidence = link.Confidence, reasoning = link.Reasoning, status = link.Status }));
                }

            default:
                throw new BatchRejectedException("unknown_operation", "The operation type is not supported.");
        }
    }
}