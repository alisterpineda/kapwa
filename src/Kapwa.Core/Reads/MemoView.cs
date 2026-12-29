namespace Kapwa.Core.Reads;

// A memo with what it links to, one list per kind of record. NextCitationNumber is the number the next
// citation the memo links to takes.
public sealed record MemoView(
    Guid Id,
    int Version,
    string? State,
    string? Date,
    DateTimeOffset AddedAt,
    int NextCitationNumber,
    IReadOnlyList<MemoPersonView> People,
    IReadOnlyList<MemoFactView> Facts,
    IReadOnlyList<MemoRelationshipView> Relationships,
    IReadOnlyList<MemoCitationView> Citations,
    IReadOnlyList<MemoSourceView> Sources,
    IReadOnlyList<MemoRepositoryView> Repositories,
    IReadOnlyList<LinkedMemoView> Memos,
    UntrustedMemoText Untrusted,
    bool IsPrivate);

public sealed record UntrustedMemoText(string Title, string? Text);

public sealed record MemoPersonView(Guid LinkId, RelatedPersonView Person);

public sealed record MemoFactView(
    Guid LinkId, Guid FactId, string Type, DateView? Date, IReadOnlyList<RelatedPersonView> Participants, UntrustedMemoFactText Untrusted);

public sealed record UntrustedMemoFactText(string? Value, string? MilitaryForce = null, string? Unit = null, string? Rank = null);

public sealed record MemoRelationshipView(
    Guid LinkId, Guid RelationshipId, string RelationshipType, string? Status, RelatedPersonView Parent, RelatedPersonView Child);

// Number is what the memo's text cites the citation by.
public sealed record MemoCitationView(
    Guid LinkId, int Number, Guid CitationId, Guid SourceId, DateView? RecordDate, UntrustedMemoCitationText Untrusted);

public sealed record UntrustedMemoCitationText(string SourceTitle, string? Locator);

public sealed record MemoSourceView(Guid LinkId, Guid SourceId, UntrustedMemoSourceText Untrusted);

public sealed record UntrustedMemoSourceText(string Title);

public sealed record MemoRepositoryView(Guid LinkId, Guid RepositoryId, UntrustedMemoRepositoryText Untrusted);

public sealed record UntrustedMemoRepositoryText(string Name);

// The memo at the other end of a link between two memos, whichever of them holds it.
public sealed record LinkedMemoView(Guid LinkId, Guid MemoId, string? State, string? Date, UntrustedLinkedMemoText Untrusted);

public sealed record UntrustedLinkedMemoText(string Title);
