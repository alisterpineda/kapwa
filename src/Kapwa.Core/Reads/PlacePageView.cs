namespace Kapwa.Core.Reads;

// A place's own page. FactCount, PersonCount and CitationCount are for exactly the place; WithPlacesWithin is for the
// place and every place inside it. The facts themselves are listed apart, in pages. In every view here the coordinates are null when the
// place has none, and when the audience does not see everyone and sees no fact at the place or inside it.
public sealed record PlacePageView(
    Guid Id,
    int Version,
    UntrustedPlaceText Untrusted,
    decimal? Latitude,
    decimal? Longitude,
    IReadOnlyList<PlaceView> Ancestors,
    IReadOnlyList<PlaceChildView> Children,
    int FactCount,
    int PersonCount,
    int CitationCount,
    PlaceTotals WithPlacesWithin);

// A place with every fact at exactly it.
public sealed record PlaceWithFactsView(
    Guid Id,
    int Version,
    UntrustedPlaceText Untrusted,
    decimal? Latitude,
    decimal? Longitude,
    IReadOnlyList<PlaceView> Ancestors,
    IReadOnlyList<PlaceChildView> Children,
    int FactCount,
    IReadOnlyList<FactView> Facts,
    int PersonCount,
    int CitationCount);

// How many facts, people in a role other than parent and citations of those facts, each person and citation once.
public sealed record PlaceTotals(int FactCount, int PersonCount, int CitationCount);

public sealed record PlaceChildView(Guid Id, Guid? ParentPlaceId, UntrustedPlaceName Untrusted, decimal? Latitude, decimal? Longitude, int FactCount, int PersonCount);

public sealed record UntrustedPlaceText(string Name, IReadOnlyList<string> AlternativeNames, string? Notes);
