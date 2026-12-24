namespace Kapwa.Core.Reads;

// One page of the facts listed on a place's page. Total counts the facts the type filter keeps; Types counts every type,
// whatever the filter, in the order of each type's earliest date.
public sealed record PlaceFactsResult(
    IReadOnlyList<FactView> Results, int Total, int Page, int PageSize,
    IReadOnlyList<PlaceFactTypeCount> Types, IReadOnlyList<PlaceWithinView> Places);

public sealed record PlaceFactTypeCount(string Type, int Count);

// A place below the one asked about, and under untrusted its name and those above it, up to but not including that one.
public sealed record PlaceWithinView(Guid Id, UntrustedPlaceWithin Untrusted);

public sealed record UntrustedPlaceWithin(IReadOnlyList<string> Names);
