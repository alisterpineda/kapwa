namespace Kapwa.Core.Reads;

public sealed record MemoTableResult(IReadOnlyList<MemoTableItem> Results, int Total, int Page, int PageSize);

// People, FactIds and RelationshipIds are the people, facts and relationships the memo links to, each in the order linked.
public sealed record MemoTableItem(
    Guid Id,
    string? State,
    string? Date,
    DateTimeOffset AddedAt,
    IReadOnlyList<RelatedPersonView> People,
    IReadOnlyList<Guid> FactIds,
    IReadOnlyList<Guid> RelationshipIds,
    UntrustedMemoTableText Untrusted,
    bool IsPrivate);

public sealed record UntrustedMemoTableText(string Title);
