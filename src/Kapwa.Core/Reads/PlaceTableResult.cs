namespace Kapwa.Core.Reads;

public sealed record PlaceTableResult(IReadOnlyList<PlaceTableItem> Results, int Total, int Page, int PageSize);

public sealed record PlaceTableItem(
    Guid Id,
    Guid? ParentPlaceId,
    int FactCount,
    int PersonCount,
    int ChildCount,
    DateTimeOffset AddedAt,
    UntrustedPlaceTableText Untrusted);

public sealed record UntrustedPlaceTableText(string Name, string? ParentPath = null, string? WrittenAs = null);
