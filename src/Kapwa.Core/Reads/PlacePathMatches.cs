namespace Kapwa.Core.Reads;

// The ways a typed place path, such as "Tinago, Maribojoc, Bohol", can be read against the places in the tree.
public sealed record PlacePathMatches(IReadOnlyList<PlacePathMatch> Matches);

// One reading of a path: the deepest place along it that already exists, or none, and the names still to create
// below it. With no names to create, the path names that place.
public sealed record PlacePathMatch(Guid? PlaceId, UntrustedPlacePath Untrusted);

// PlaceNames is the existing place's name, then those of the places above it up to the root. NewNames run from the
// one just below that place down to the one the path names.
public sealed record UntrustedPlacePath(IReadOnlyList<string> PlaceNames, IReadOnlyList<string> NewNames);
