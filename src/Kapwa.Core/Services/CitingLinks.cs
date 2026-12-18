using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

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

    // Removes the fact's or relationship's citation links named and links it to each citation given that it has no
    // link to yet, after that citation's last link of its kind. Only the links named go, so a link added
    // since the editor read the fact or relationship stays; a link named that is already gone is passed over, and a
    // link named that belongs to another record is refused.
    public static async Task ChangeLinksAsync(
        KapwaDbContext db,
        TreeWrites writes,
        IReadOnlyList<ExistingCitation>? addCitations,
        IReadOnlyList<Guid>? removeLinkIds,
        Guid targetId,
        bool fact,
        CancellationToken ct)
    {
        List<Guid> added = addCitations is null ? [] : CitationIds(addCitations);
        HashSet<Guid> removed = removeLinkIds?.ToHashSet() ?? [];
        if (added.Count == 0 && removed.Count == 0)
        {
            return;
        }

        List<CitationLink> links = await db.CitationLinks.AsNoTracking()
            .Where(l => fact ? l.FactId == targetId : l.RelationshipId == targetId)
            .ToListAsync(ct);
        if (removed.Count > 0
            && await db.CitationLinks.AnyAsync(l => removed.Contains(l.Id) && (fact ? l.FactId != targetId : l.RelationshipId != targetId), ct))
        {
            throw new WriteRejectedException("invalid_value", "A citation link to remove is not one of this record's.");
        }

        foreach (CitationLink link in links.Where(l => removed.Contains(l.Id)))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, link.Id, ct);
        }

        HashSet<Guid> kept = links.Where(l => !removed.Contains(l.Id)).Select(l => l.CitationId).ToHashSet();
        await AddLinksAsync(db, writes, added.Where(id => !kept.Contains(id)).ToList(), targetId, fact, createdTarget: false, ct);
    }
}

// A citation already in the tree, by ID, that a fact or relationship is to cite.
public sealed record ExistingCitation(Guid CitationId);
