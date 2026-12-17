namespace Kapwa.Core.Reads;

public sealed record FileTableResult(IReadOnlyList<FileTableItem> Results, int Total, int Page, int PageSize, FileListFacets Facets);

public sealed record FileTableItem(
    Guid Id,
    Guid SourceId,
    string ContentType,
    long ByteSize,
    DateTimeOffset UploadedAt,
    IReadOnlyList<Guid> RepositoryIds,
    UntrustedFileTableText Untrusted);

public sealed record UntrustedFileTableText(
    string? Name,
    string? OriginalFileName,
    string SourceTitle,
    IReadOnlyList<string> RepositoryNames);

public sealed record FileListFacets(IReadOnlyDictionary<string, int> Type);
