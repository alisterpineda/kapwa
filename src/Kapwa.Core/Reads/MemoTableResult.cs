namespace Kapwa.Core.Reads;

public sealed record MemoTableResult(IReadOnlyList<MemoTableItem> Results, int Total, int Page, int PageSize);

// FactIds and RelationshipIds are the facts and relationships the memo links to.
public sealed record MemoTableItem(
    Guid Id,
    string? State,
    string? Date,
    DateTimeOffset AddedAt,
    IReadOnlyList<Guid> FactIds,
    IReadOnlyList<Guid> RelationshipIds,
    UntrustedMemoTableText Untrusted,
    bool IsPrivate);

public sealed record UntrustedMemoTableText(string Title);
