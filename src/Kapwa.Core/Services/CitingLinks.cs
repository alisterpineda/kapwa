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

    // Writes a link from each citation to the fact or relationship, after that citation's last link of its kind,
    // refusing more than MaxCitations. Answers the IDs of the links, in the order the citations were given.
    public static async Task<List<Guid>> AddLinksAsync(
        KapwaDbContext db,
        TreeWrites writes,
        IReadOnlyList<Guid> citationIds,
        Guid targetId,
        bool fact,
        bool createdTarget,
        CancellationToken ct)
    {
        if (citationIds.Count > MaxCitations)
        {
            throw new WriteRejectedException("invalid_value", $"Cite at most {MaxCitations} citations at once.");
        }

        List<Guid> linkIds = [];
        foreach (Guid citationId in citationIds)
        {
            int position = await EvidenceService.NextLinkPositionAsync(db, citationId, fact, ct);
            linkIds.Add(await writes.CreateCitationLinkAsync(
                citationId, position, fact ? targetId : null, fact ? null : targetId, createdTarget, ct));
        }

        return linkIds;
    }
}
