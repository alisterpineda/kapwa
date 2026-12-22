namespace Kapwa.Core.Reads;

public sealed record SourceTableResult(IReadOnlyList<SourceTableItem> Results, int Total, int Page, int PageSize, bool ShowsFiles);

// FileCount is null when the audience may not read source files.
public sealed record SourceTableItem(
    Guid Id,
    DateView? Date,
    int RepositoryCount,
    int CitationCount,
    int? FileCount,
    DateTimeOffset AddedAt,
    UntrustedSourceTableText Untrusted,
    bool IsPrivate);

public sealed record UntrustedSourceTableText(string Title);
