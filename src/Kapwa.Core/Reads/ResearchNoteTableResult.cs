namespace Kapwa.Core.Reads;

public sealed record ResearchNoteTableResult(IReadOnlyList<ResearchNoteTableItem> Results, int Total, int Page, int PageSize);

// FactIds and RelationshipIds are the facts and relationships the note links to.
public sealed record ResearchNoteTableItem(
    Guid Id,
    string? State,
    string? Date,
    DateTimeOffset AddedAt,
    IReadOnlyList<Guid> FactIds,
    IReadOnlyList<Guid> RelationshipIds,
    UntrustedResearchNoteTableText Untrusted,
    bool IsPrivate);

public sealed record UntrustedResearchNoteTableText(string Title);
