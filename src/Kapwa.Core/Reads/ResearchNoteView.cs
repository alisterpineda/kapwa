namespace Kapwa.Core.Reads;

// A research note with what it links to, one list per kind of record. NextCitationNumber is the number the next
// citation the note links to takes.
public sealed record ResearchNoteView(
    Guid Id,
    int Version,
    string? State,
    string? Date,
    DateTimeOffset AddedAt,
    int NextCitationNumber,
    IReadOnlyList<ResearchNotePersonView> People,
    IReadOnlyList<ResearchNoteFactView> Facts,
    IReadOnlyList<ResearchNoteRelationshipView> Relationships,
    IReadOnlyList<ResearchNoteCitationView> Citations,
    IReadOnlyList<ResearchNoteSourceView> Sources,
    IReadOnlyList<ResearchNoteRepositoryView> Repositories,
    IReadOnlyList<LinkedResearchNoteView> Notes,
    UntrustedResearchNoteText Untrusted,
    bool IsPrivate);

public sealed record UntrustedResearchNoteText(string Title, string? Text);

public sealed record ResearchNotePersonView(Guid LinkId, RelatedPersonView Person);

public sealed record ResearchNoteFactView(
    Guid LinkId, Guid FactId, string Type, DateView? Date, IReadOnlyList<RelatedPersonView> Participants, UntrustedResearchNoteFactText Untrusted);

public sealed record UntrustedResearchNoteFactText(string? Value);

public sealed record ResearchNoteRelationshipView(
    Guid LinkId, Guid RelationshipId, string RelationshipType, string? Status, RelatedPersonView Parent, RelatedPersonView Child);

// Number is what the note's text cites the citation by.
public sealed record ResearchNoteCitationView(
    Guid LinkId, int Number, Guid CitationId, Guid SourceId, DateView? RecordDate, UntrustedResearchNoteCitationText Untrusted);

public sealed record UntrustedResearchNoteCitationText(string SourceTitle, string? Locator);

public sealed record ResearchNoteSourceView(Guid LinkId, Guid SourceId, UntrustedResearchNoteSourceText Untrusted);

public sealed record UntrustedResearchNoteSourceText(string Title);

public sealed record ResearchNoteRepositoryView(Guid LinkId, Guid RepositoryId, UntrustedResearchNoteRepositoryText Untrusted);

public sealed record UntrustedResearchNoteRepositoryText(string Name);

// The note at the other end of a link between two notes, whichever of them holds it.
public sealed record LinkedResearchNoteView(Guid LinkId, Guid NoteId, string? State, string? Date, UntrustedLinkedResearchNoteText Untrusted);

public sealed record UntrustedLinkedResearchNoteText(string Title);
