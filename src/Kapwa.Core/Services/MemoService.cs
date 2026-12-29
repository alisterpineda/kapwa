using Kapwa.Core.Model;
using Kapwa.Core.Reads;
using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Services;

public class MemoService(TreeWriter writer, TreeWrites writes, KapwaDbContext db, IReadProjection projection, ReadAudience audience)
{
    // The most links one write may add.
    private const int MaxLinks = 50;

    public async Task<MemoView?> GetAsync(Actor actor, Guid memoId, CancellationToken ct)
    {
        AudienceRules rules = await audience.ForAsync(actor, ct);
        Memo? memo = await db.Memos.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memoId, ct);
        if (memo is null)
        {
            return null;
        }

        return projection.Project(rules, await ViewAsync(rules, memo, ct));
    }

    public async Task<CreateMemoResult> CreateAsync(Actor actor, NewMemo memo, CancellationToken ct)
    {
        IReadOnlyList<MemoTarget> targets = memo.Links ?? [];
        CheckTargets(targets);

        (Guid? batchId, Guid memoId) = await writer.RunAsync(
            actor,
            async ct =>
            {
                Guid id = await writes.CreateMemoAsync(new(memo.Title, memo.Text, memo.Date, memo.State, memo.IsPrivate), ct);
                await LinkAsync(id, targets, ct);
                return id;
            },
            ct);
        return new CreateMemoResult(batchId ?? throw new InvalidOperationException("The write saved nothing."), memoId);
    }

    // Links the memo to each record in one batch, and answers the links' IDs in the order the records were given.
    public async Task<IReadOnlyList<Guid>> AddLinksAsync(Actor actor, Guid memoId, IReadOnlyList<MemoTarget>? targets, CancellationToken ct)
    {
        if (targets is not { Count: > 0 })
        {
            throw new WriteRejectedException("invalid_value", "Give at least one link.");
        }

        CheckTargets(targets);
        (_, List<Guid> linkIds) = await writer.RunAsync(actor, ct => LinkAsync(memoId, targets, ct), ct);
        return linkIds;
    }

    // Removes a link of this memo: one it holds, or one another memo holds to it.
    public async Task RemoveLinkAsync(Actor actor, Guid memoId, Guid linkId, CancellationToken ct) =>
        await writer.RunAsync(actor, ct => RemoveOwnLinkAsync(memoId, linkId, ct), ct);

    // Replaces the memo's title, text, date and state: one the edit leaves out is emptied. Whether the memo is private stays as
    // it is stored unless the edit says.
    public async Task UpdateAsync(Actor actor, Guid memoId, MemoEdit edit, CancellationToken ct) =>
        await writer.RunAsync(
            actor,
            async ct =>
            {
                Memo stored = await db.Memos.AsNoTracking().SingleOrDefaultAsync(m => m.Id == memoId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The memo does not exist.");
                await writes.UpdateMemoAsync(memoId, new(edit.Title, edit.Text, edit.Date, edit.State, edit.IsPrivate ?? stored.IsPrivate), ct);
            },
            ct);

    // Changes the values the patch gives, empties those Clear lists and keeps the rest, then removes the links it names and adds
    // the new ones, all in one batch.
    public async Task<UpdateResult> PatchAsync(Actor actor, Guid memoId, MemoPatch patch, CancellationToken ct)
    {
        HashSet<string> clear = PatchValues.Cleared(patch.Clear, ["text", "date", "state"]);
        IReadOnlyList<MemoTarget> targets = patch.AddLinks ?? [];
        CheckTargets(targets);

        Guid? batchId = await writer.RunAsync(
            actor,
            async ct =>
            {
                Memo stored = await db.Memos.AsNoTracking().SingleOrDefaultAsync(m => m.Id == memoId, ct)
                    ?? throw new WriteRejectedException("record_not_found", "The memo does not exist.");
                await writes.UpdateMemoAsync(
                    memoId,
                    new(
                        patch.Title ?? stored.Title,
                        PatchValues.Overlay("text", patch.Text, stored.Text, clear),
                        PatchValues.Overlay("date", patch.Date, stored.Date, clear),
                        PatchValues.Overlay("state", patch.State, stored.State, clear),
                        patch.IsPrivate ?? stored.IsPrivate),
                    ct);
                foreach (Guid linkId in patch.RemoveLinkIds ?? [])
                {
                    await RemoveOwnLinkAsync(memoId, linkId, ct);
                }

                await LinkAsync(memoId, targets, ct);
            },
            ct);
        return new UpdateResult(batchId, memoId);
    }

    // Deletes a memo with its links.
    public async Task<DeleteResult> DeleteAsync(Actor actor, Guid memoId, CancellationToken ct) =>
        new(await writer.RunAsync(actor, ct => writes.DeleteAsync(RecordTypes.Memo, memoId, ct), ct));

    private static void CheckTargets(IReadOnlyList<MemoTarget> targets)
    {
        if (targets.Count > MaxLinks)
        {
            throw new WriteRejectedException("invalid_value", $"Add at most {MaxLinks} links at once.");
        }

        if (targets.Any(t => t is null))
        {
            throw new WriteRejectedException("invalid_value", "Each link must name a record.");
        }
    }

    // Removes a link that has the memo at either end, and refuses any other.
    private async Task RemoveOwnLinkAsync(Guid memoId, Guid linkId, CancellationToken ct)
    {
        if (!await db.MemoLinks.AnyAsync(l => l.Id == linkId && (l.MemoId == memoId || l.LinkedMemoId == memoId), ct))
        {
            throw new WriteRejectedException("record_not_found", "The memo has no such link.");
        }

        await writes.DeleteAsync(RecordTypes.MemoLink, linkId, ct);
    }

    private async Task<List<Guid>> LinkAsync(Guid memoId, IReadOnlyList<MemoTarget> targets, CancellationToken ct)
    {
        List<Guid> linkIds = [];
        foreach (MemoTarget target in targets)
        {
            linkIds.Add(await writes.CreateMemoLinkAsync(memoId, target, ct));
        }

        return linkIds;
    }

    // Each list follows the order the links were made in, the citations the order of their numbers.
    private async Task<MemoView> ViewAsync(AudienceRules rules, Memo memo, CancellationToken ct)
    {
        IQueryable<MemoLink> links = db.MemoLinks.AsNoTracking().Where(l => l.MemoId == memo.Id);

        var personRows = await (
            from l in links
            join p in db.Persons on l.PersonId equals p.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, PersonId = p.Id })
            .ToListAsync(ct);
        var factRows = await (
            from l in links
            join f in db.Facts.AsNoTracking() on l.FactId equals f.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, Fact = f })
            .ToListAsync(ct);
        var relationshipRows = await (
            from l in links
            join r in db.Relationships.AsNoTracking() on l.RelationshipId equals r.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, Relationship = r })
            .ToListAsync(ct);

        Guid[] factIds = factRows.Select(r => r.Fact.Id).ToArray();
        List<FactParticipant> participants = await db.FactParticipants.AsNoTracking()
            .Where(p => factIds.Contains(p.FactId))
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(ct);
        ILookup<Guid, FactParticipant> participantsOf = participants.ToLookup(p => p.FactId);
        var sharedFacts = factRows
            .Select(r => (r.LinkId, r.Fact, Share: rules.ShareOf(participantsOf[r.Fact.Id].Select(p => (p.PersonId, p.Role)))))
            .Where(r => r.Share != FactShare.Dropped)
            .ToList();

        Guid[] personIds =
        [
            .. personRows.Select(r => r.PersonId),
            .. participants.Select(p => p.PersonId),
            .. relationshipRows.SelectMany(r => new[] { r.Relationship.FromPersonId, r.Relationship.ToPersonId }),
        ];
        Dictionary<Guid, string?> firstNames = await ReadQueries.FirstNamesAsync(db, personIds, ct);
        Dictionary<Guid, string> sexes = await ReadQueries.SexesAsync(db, personIds, ct);
        Dictionary<Guid, (Fact? Birth, Fact? Death)> lives = await ReadQueries.PreferredLifeFactsAsync(db, personIds, ct);
        RelatedPersonView Related(Guid id) => ReadQueries.ViewRelated(id, firstNames, sexes, lives);

        var citationRows = await (
            from l in links
            join c in db.Citations.AsNoTracking() on l.CitationId equals c.Id
            join s in db.Sources.AsNoTracking() on c.SourceId equals s.Id
            orderby l.Number
            select new { LinkId = l.Id, l.Number, Citation = c, Source = s })
            .ToListAsync(ct);
        var sourceRows = await (
            from l in links
            join s in db.Sources on l.SourceId equals s.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, s.Id, s.Title })
            .ToListAsync(ct);
        var repositoryRows = await (
            from l in links
            join r in db.Repositories on l.RepositoryId equals r.Id
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, r.Id, r.Name })
            .ToListAsync(ct);
        var memoRows = await (
            from l in db.MemoLinks.AsNoTracking()
            from m in db.Memos.AsNoTracking()
            where (l.MemoId == memo.Id && m.Id == l.LinkedMemoId) || (l.LinkedMemoId == memo.Id && m.Id == l.MemoId)
            orderby l.CreatedAt, l.Id
            select new { LinkId = l.Id, m.Id, m.State, m.Date, m.Title })
            .ToListAsync(ct);

        return new MemoView(
            memo.Id,
            memo.Version,
            memo.State,
            memo.Date,
            memo.CreatedAt,
            await ReadQueries.NextCitationNumberAsync(db, memo.Id, ct),
            People: [.. personRows.Select(r => new MemoPersonView(r.LinkId, Related(r.PersonId)))],
            Facts:
            [
                .. sharedFacts.Select(r => new MemoFactView(
                    r.LinkId,
                    r.Fact.Id,
                    r.Fact.Type,
                    r.Share == FactShare.Stripped ? null : ReadQueries.ViewDate(r.Fact),
                    [.. participantsOf[r.Fact.Id].Select(p => p.PersonId).Distinct().Select(Related)],
                    r.Share == FactShare.Stripped
                        ? new UntrustedMemoFactText(null)
                        : new UntrustedMemoFactText(r.Fact.Value, r.Fact.Fields?.MilitaryForce, r.Fact.Fields?.Unit, r.Fact.Fields?.Rank))),
            ],
            Relationships:
            [
                .. relationshipRows.Select(r => new MemoRelationshipView(
                    r.LinkId,
                    r.Relationship.Id,
                    r.Relationship.RelationshipType,
                    r.Relationship.Status,
                    Related(r.Relationship.FromPersonId),
                    Related(r.Relationship.ToPersonId))),
            ],
            Citations:
            [
                .. citationRows.Select(r => new MemoCitationView(
                    r.LinkId,
                    r.Number!.Value,
                    r.Citation.Id,
                    r.Source.Id,
                    ReadQueries.RecordDate(r.Citation, r.Source),
                    new UntrustedMemoCitationText(r.Source.Title, r.Citation.Locator))),
            ],
            Sources: [.. sourceRows.Select(r => new MemoSourceView(r.LinkId, r.Id, new UntrustedMemoSourceText(r.Title)))],
            Repositories: [.. repositoryRows.Select(r => new MemoRepositoryView(r.LinkId, r.Id, new UntrustedMemoRepositoryText(r.Name)))],
            Memos: [.. memoRows.Select(r => new LinkedMemoView(r.LinkId, r.Id, r.State, r.Date, new UntrustedLinkedMemoText(r.Title)))],
            new UntrustedMemoText(memo.Title, memo.Text),
            memo.IsPrivate);
    }
}

public sealed record NewMemo(
    string Title, string? Text = null, string? Date = null, string? State = null, IReadOnlyList<MemoTarget>? Links = null, bool IsPrivate = false);

public sealed record MemoEdit(string Title, string? Text = null, string? Date = null, string? State = null, bool? IsPrivate = null);

// The values a change to a memo gives; a value left null keeps what is stored, and a name listed in Clear empties its value.
public sealed record MemoPatch(
    string? Title = null,
    string? Text = null,
    string? Date = null,
    string? State = null,
    IReadOnlyList<string>? Clear = null,
    IReadOnlyList<MemoTarget>? AddLinks = null,
    IReadOnlyList<Guid>? RemoveLinkIds = null,
    bool? IsPrivate = null);
