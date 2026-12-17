namespace Kapwa.Core.Reads;

public sealed record RepositoryTableResult(IReadOnlyList<RepositoryTableItem> Results, int Total, int Page, int PageSize);

public sealed record RepositoryTableItem(
    Guid Id,
    int SourceCount,
    DateTimeOffset AddedAt,
    UntrustedRepositoryTableText Untrusted);

public sealed record UntrustedRepositoryTableText(string Name, string? Url);
