namespace Kapwa.Core.Reads;

public sealed record PlacePageView(
    Guid Id,
    int Version,
    UntrustedPlaceText Untrusted,
    IReadOnlyList<PlaceView> Ancestors,
    IReadOnlyList<PlaceChildView> Children,
    int FactCount,
    IReadOnlyList<FactView> Facts,
    int PersonCount,
    int CitationCount);

public sealed record PlaceChildView(Guid Id, Guid? ParentPlaceId, UntrustedPlaceName Untrusted, int FactCount, int PersonCount);

public sealed record UntrustedPlaceText(string Name, IReadOnlyList<string> AlternativeNames, string? Notes);
