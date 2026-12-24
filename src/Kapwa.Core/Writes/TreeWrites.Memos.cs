using System.Linq.Expressions;

using Kapwa.Core.Model;
using Kapwa.Core.Reads;

using Microsoft.EntityFrameworkCore;

namespace Kapwa.Core.Writes;

// The record a memo links to: exactly one of the IDs is given.
public sealed record MemoTarget(
    Guid? PersonId = null,
    Guid? FactId = null,
    Guid? RelationshipId = null,
    Guid? CitationId = null,
    Guid? SourceId = null,
    Guid? RepositoryId = null,
    Guid? MemoId = null);

public partial class TreeWrites
{
    public async Task<Guid> CreateMemoAsync(MemoValues values, CancellationToken ct)
    {
        RequireRun();

        Memo memo = new() { CreatedAt = clock.GetUtcNow(), Title = values.Title };
        SetMemo(memo, values);
        db.Memos.Add(memo);
        await db.SaveChangesAsync(ct);
        return memo.Id;
    }

    public async Task UpdateMemoAsync(Guid memoId, MemoValues values, CancellationToken ct)
    {
        RequireRun();

        Memo memo = await LoadAsync<Memo>(memoId, ct);
        SetMemo(memo, values);
        MarkUpdated(memo);
        await db.SaveChangesAsync(ct);
    }

    // Links a memo to the one record the target names. A citation takes the memo's next citation number.
    public async Task<Guid> CreateMemoLinkAsync(Guid memoId, MemoTarget target, CancellationToken ct)
    {
        RequireRun();
        (string RecordType, Guid? Id)[] targets =
        [
            (RecordTypes.Person, target.PersonId),
            (RecordTypes.Fact, target.FactId),
            (RecordTypes.Relationship, target.RelationshipId),
            (RecordTypes.Citation, target.CitationId),
            (RecordTypes.Source, target.SourceId),
            (RecordTypes.Repository, target.RepositoryId),
            (RecordTypes.Memo, target.MemoId),
        ];
        if (targets.Where(t => t.Id is not null).ToArray() is not [(string recordType, Guid targetId)])
        {
            throw new WriteRejectedException(
                "invalid_value", "A memo link names exactly one of a person, fact, relationship, citation, source, repository and memo.");
        }

        await ResolveAsync<Memo>(memoId, ct);
        if (target.MemoId == memoId)
        {
            throw new WriteRejectedException("invalid_value", "A memo cannot link to itself.");
        }

        MemoLink link = new()
        {
            CreatedAt = clock.GetUtcNow(),
            MemoId = memoId,
            PersonId = target.PersonId is { } person ? await ResolveAsync<Person>(person, ct) : null,
            FactId = target.FactId is { } fact ? await ResolveAsync<Fact>(fact, ct) : null,
            RelationshipId = target.RelationshipId is { } relationship ? await ResolveAsync<Relationship>(relationship, ct) : null,
            CitationId = target.CitationId is { } citation ? await ResolveAsync<Citation>(citation, ct) : null,
            SourceId = target.SourceId is { } source ? await ResolveAsync<Source>(source, ct) : null,
            RepositoryId = target.RepositoryId is { } repository ? await ResolveAsync<Repository>(repository, ct) : null,
            LinkedMemoId = target.MemoId is { } other ? await ResolveAsync<Memo>(other, ct) : null,
        };

        // A link between two memos shows on both, so one that runs the other way already links them.
        if (await db.MemoLinks.Where(l => l.MemoId == memoId).AnyAsync(MemoLinksTo[recordType](targetId), ct)
            || await db.MemoLinks.AnyAsync(l => l.MemoId == target.MemoId && l.LinkedMemoId == memoId, ct))
        {
            throw MemoAlreadyLinked();
        }

        if (link.CitationId is not null)
        {
            link.Number = await ReadQueries.NextCitationNumberAsync(db, memoId, ct);
        }

        db.MemoLinks.Add(link);
        await db.SaveChangesAsync(ct);
        return link.Id;
    }

    // Points a memo's link to a person, fact or relationship at another of those. A link to anything else stays where it is.
    public async Task MoveMemoLinkAsync(Guid memoLinkId, MemoTarget target, CancellationToken ct)
    {
        RequireRun();
        (string RecordType, Guid? Id)[] targets =
        [
            (RecordTypes.Person, target.PersonId),
            (RecordTypes.Fact, target.FactId),
            (RecordTypes.Relationship, target.RelationshipId),
        ];
        MemoTarget movable = new(target.PersonId, target.FactId, target.RelationshipId);
        if (target != movable || targets.Where(t => t.Id is not null).ToArray() is not [(string recordType, Guid targetId)])
        {
            throw UnmovableMemoLink();
        }

        MemoLink link = await LoadAsync<MemoLink>(memoLinkId, ct);
        if (link is { PersonId: null, FactId: null, RelationshipId: null })
        {
            throw UnmovableMemoLink();
        }

        Guid? personId = target.PersonId is { } person ? await ResolveAsync<Person>(person, ct) : null;
        Guid? factId = target.FactId is { } fact ? await ResolveAsync<Fact>(fact, ct) : null;
        Guid? relationshipId = target.RelationshipId is { } relationship ? await ResolveAsync<Relationship>(relationship, ct) : null;
        if (await db.MemoLinks.Where(l => l.MemoId == link.MemoId && l.Id != link.Id).AnyAsync(MemoLinksTo[recordType](targetId), ct))
        {
            throw MemoAlreadyLinked();
        }

        link.PersonId = personId;
        link.FactId = factId;
        link.RelationshipId = relationshipId;
        MarkUpdated(link);
        await db.SaveChangesAsync(ct);
    }

    private static WriteRejectedException MemoAlreadyLinked() =>
        new("already_linked", "The memo already links to that record.");

    private static WriteRejectedException UnmovableMemoLink() =>
        new("invalid_value", "A memo link moves only between a person, a fact and a relationship, to exactly one of them.");

    private static void SetMemo(Memo memo, MemoValues values)
    {
        CheckRequiredText(values.Title, TextLimits.Short, "A memo needs a title.");
        CheckText(values.Text, TextLimits.Notes);
        CheckOptionalMember(values.State, Vocabulary.MemoStates, "invalid_value", "The memo state");
        SetDate(memo, values.Date);
        memo.Title = values.Title;
        memo.Text = values.Text;
        memo.State = values.State;
        memo.IsPrivate = values.IsPrivate;
        memo.SearchText = TextNormalizer.MemoSearchText(values.Title, values.Text);
    }

    // The memo links that point at a record, for each record type a memo links to.
    private static readonly Dictionary<string, Func<Guid, Expression<Func<MemoLink, bool>>>> MemoLinksTo = new()
    {
        [RecordTypes.Person] = id => l => l.PersonId == id,
        [RecordTypes.Fact] = id => l => l.FactId == id,
        [RecordTypes.Relationship] = id => l => l.RelationshipId == id,
        [RecordTypes.Citation] = id => l => l.CitationId == id,
        [RecordTypes.Source] = id => l => l.SourceId == id,
        [RecordTypes.Repository] = id => l => l.RepositoryId == id,
        [RecordTypes.Memo] = id => l => l.LinkedMemoId == id,
    };

    // A memo goes with its own links; those other memos hold to it go as any deleted record's do.
    private async Task DeleteMemoAsync(Guid id, CancellationToken ct)
    {
        await DeleteRowsAsync<MemoLink>(l => l.MemoId == id, ct);
        await DeleteRowAsync<Memo>(id, null, ct);
    }
}
