using Kapwa.Core.Conclusions;
using Kapwa.Core.Model;
using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

// How a write makes a fact or relationship cite existing citations, for the writes that cite several at once.
internal static class CitingLinks
{
    // The most citations one write links a fact or relationship to anew.
    public const int MaxCitations = 20;

    // The IDs of the citations given, each once, in the order given; a list in which one gives no ID is refused.
    public static List<Guid> CitationIds(IReadOnlyList<ExistingCitation> citations)
    {
        if (citations.Any(c => c is null))
        {
            throw new WriteRejectedException("invalid_value", "Each citation must give its ID.");
        }

        return citations.Select(c => c.CitationId).Distinct().ToList();
    }

    // Adds to the plan a link from each citation to the fact or relationship, after that citation's last link of its
    // kind, refusing more than MaxCitations. Answers the keys of the links' IDs in the plan, named from refPrefix and
    // numbered in order, or none when no prefix is given.
    public static async Task<List<string>> AddLinksAsync(
        KapwaDbContext db,
        WritePlan plan,
        TreeWrites writes,
        IReadOnlyList<Guid> citationIds,
        PlanId target,
        bool fact,
        bool createdTarget,
        string? refPrefix,
        CancellationToken ct)
    {
        if (citationIds.Count > MaxCitations)
        {
            throw new WriteRejectedException("invalid_value", $"Cite at most {MaxCitations} citations at once.");
        }

        List<string> refs = [];
        foreach (Guid citationId in citationIds)
        {
            int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact, ct);
            string? linkRef = refPrefix is null ? null : $"{refPrefix}{refs.Count}";
            Guid linkedCitationId = citationId;
            plan.Add(async ct =>
            {
                Guid targetId = target.Resolve(plan);
                Guid linkId = await writes.CreateCitationLinkAsync(
                    linkedCitationId, position, fact ? targetId : null, fact ? null : targetId, createdTarget, ct);
                if (linkRef is not null)
                {
                    plan.Ids[linkRef] = linkId;
                }
            });
            if (linkRef is not null)
            {
                refs.Add(linkRef);
            }
        }

        return refs;
    }
}
