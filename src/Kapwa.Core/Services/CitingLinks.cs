using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

// What a citation link cites; each kind's links are numbered apart on a citation.
internal enum LinkTarget { Fact, Relationship, Association }

// How a write makes a fact, relationship or association cite existing citations, for the writes that cite several at once.
internal static class CitingLinks
{
    // The most citations one write links a fact, relationship or association to anew.
    public const int MaxCitations = 20;

    // The ID of what the link cites when it cites the kind given, or null.
    public static Guid? TargetOf(CitationLink link, LinkTarget target) => target switch
    {
        LinkTarget.Fact => link.FactId,
        LinkTarget.Relationship => link.RelationshipId,
        LinkTarget.Association => link.AssociationId,
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // The ID as the fact, relationship or association a link names, the other two being none.
    public static (Guid? Fact, Guid? Relationship, Guid? Association) IdsOf(LinkTarget target, Guid targetId) => target switch
    {
        LinkTarget.Fact => (targetId, null, null),
        LinkTarget.Relationship => (null, targetId, null),
        LinkTarget.Association => (null, null, targetId),
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // The links that cite the fact, relationship or association given, in a form the database can run.
    public static Expression<Func<CitationLink, bool>> Citing(LinkTarget target, Guid targetId) => target switch
    {
        LinkTarget.Fact => l => l.FactId == targetId,
        LinkTarget.Relationship => l => l.RelationshipId == targetId,
        LinkTarget.Association => l => l.AssociationId == targetId,
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // The links that cite a record of the kind given, in a form the database can run.
    public static Expression<Func<CitationLink, bool>> OfKind(LinkTarget target) => target switch
    {
        LinkTarget.Fact => l => l.FactId != null,
        LinkTarget.Relationship => l => l.RelationshipId != null,
        LinkTarget.Association => l => l.AssociationId != null,
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // Deletes the record's citation links, then the record and what hangs off it.
    public static Task DeleteTargetAsync(TreeWrites writes, KapwaDbContext db, LinkTarget target, Guid targetId, CancellationToken ct) => target switch
    {
        LinkTarget.Fact => FactService.DeleteFactRecordsAsync(writes, db, targetId, ct),
        LinkTarget.Relationship => DeleteWithLinksAsync(writes, db, target, RecordTypes.Relationship, targetId, ct),
        LinkTarget.Association => DeleteWithLinksAsync(writes, db, target, RecordTypes.Association, targetId, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    // Deletes a relationship or an association, refusing one that does not exist and, when refuseCited is set, one a citation cites.
    public static async Task DeleteCitedRecordAsync(
        TreeWrites writes, KapwaDbContext db, LinkTarget target, Guid targetId, bool refuseCited, string noun, CancellationToken ct)
    {
        bool exists = target switch
        {
            LinkTarget.Relationship => await db.Relationships.AnyAsync(r => r.Id == targetId, ct),
            LinkTarget.Association => await db.Associations.AnyAsync(a => a.Id == targetId, ct),
            _ => throw new ArgumentOutOfRangeException(nameof(target)),
        };
        if (!exists)
        {
            throw new WriteRejectedException("record_not_found", $"The {noun} does not exist.");
        }

        if (refuseCited && await db.CitationLinks.AnyAsync(Citing(target, targetId), ct))
        {
            throw new WriteRejectedException("record_in_use", $"A citation cites the {noun}, so it cannot be deleted.");
        }

        await DeleteTargetAsync(writes, db, target, targetId, ct);
    }

    // Deletes the record's citation links, then the record.
    private static async Task DeleteWithLinksAsync(TreeWrites writes, KapwaDbContext db, LinkTarget target, string recordType, Guid targetId, CancellationToken ct)
    {
        foreach (Guid id in await db.CitationLinks.Where(Citing(target, targetId)).Select(l => l.Id).ToListAsync(ct))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, id, ct);
        }

        await writes.DeleteAsync(recordType, targetId, ct);
    }

    // The IDs of the citations given, each once, in the order given; a list in which one gives no ID is refused.
    public static List<Guid> CitationIds(IReadOnlyList<ExistingCitation> citations)
    {
        if (citations.Any(c => c is null))
        {
            throw new WriteRejectedException("invalid_value", "Each citation must give its ID.");
        }

        return citations.Select(c => c.CitationId).Distinct().ToList();
    }

    // Writes a link from each citation to the fact, relationship or association, after that citation's last link of its kind,
    // refusing more than MaxCitations. Answers the IDs of the links, in the order the citations were given.
    public static async Task<List<Guid>> AddLinksAsync(
        KapwaDbContext db,
        TreeWrites writes,
        IReadOnlyList<Guid> citationIds,
        Guid targetId,
        LinkTarget target,
        bool createdTarget,
        CancellationToken ct)
    {
        if (citationIds.Count > MaxCitations)
        {
            throw new WriteRejectedException("invalid_value", $"Cite at most {MaxCitations} citations at once.");
        }

        (Guid? factId, Guid? relationshipId, Guid? associationId) = IdsOf(target, targetId);
        List<Guid> linkIds = [];
        foreach (Guid citationId in citationIds)
        {
            int position = await EvidenceService.NextLinkPositionAsync(db, citationId, target, ct);
            linkIds.Add(await writes.CreateCitationLinkAsync(citationId, position, factId, relationshipId, associationId, createdTarget, ct));
        }

        return linkIds;
    }

    // Removes the record's citation links named and links it to each citation given that it has no
    // link to yet, after that citation's last link of its kind. Only the links named go, so a link added
    // since the editor read the record stays; a link named that is already gone is passed over, and a
    // link named that belongs to another record is refused.
    public static async Task ChangeLinksAsync(
        KapwaDbContext db,
        TreeWrites writes,
        IReadOnlyList<ExistingCitation>? addCitations,
        IReadOnlyList<Guid>? removeLinkIds,
        Guid targetId,
        LinkTarget target,
        CancellationToken ct)
    {
        List<Guid> added = addCitations is null ? [] : CitationIds(addCitations);
        HashSet<Guid> removed = removeLinkIds?.ToHashSet() ?? [];
        if (added.Count == 0 && removed.Count == 0)
        {
            return;
        }

        List<CitationLink> links = await db.CitationLinks.AsNoTracking().Where(Citing(target, targetId)).ToListAsync(ct);
        if (removed.Count > 0
            && (await db.CitationLinks.AsNoTracking().Where(l => removed.Contains(l.Id)).ToListAsync(ct)).Any(l => TargetOf(l, target) != targetId))
        {
            throw new WriteRejectedException("invalid_value", "A citation link to remove is not one of this record's.");
        }

        foreach (CitationLink link in links.Where(l => removed.Contains(l.Id)))
        {
            await writes.DeleteAsync(RecordTypes.CitationLink, link.Id, ct);
        }

        HashSet<Guid> kept = links.Where(l => !removed.Contains(l.Id)).Select(l => l.CitationId).ToHashSet();
        await AddLinksAsync(db, writes, added.Where(id => !kept.Contains(id)).ToList(), targetId, target, createdTarget: false, ct);
    }
}

// A citation already in the tree, by ID, that a fact, relationship or association is to cite.
public sealed record ExistingCitation(Guid CitationId);
