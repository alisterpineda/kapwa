namespace Kapwa.Core.Reads;

// The places to draw on a map of the whole tree. UnmappedPlaceCount is how many places have facts the filters keep and
// neither coordinates nor a place above them that has any. AvailableFactTypes are the types of the facts at any place,
// whatever the filters.
public sealed record PlaceMapResult(IReadOnlyList<PlaceMapPin> Pins, int UnmappedPlaceCount, IReadOnlyList<string> AvailableFactTypes);

// A place with coordinates and facts to show. Depth is how many places it is in. DirectFactCount counts the facts at the place itself. RolledUp counts the
// facts at the places inside it that have no coordinates, each at the nearest place above that has them, and
// RolledUpPlaces names the few of those places with the most facts.
public sealed record PlaceMapPin(
    Guid PlaceId,
    decimal Latitude,
    decimal Longitude,
    int Depth,
    int DirectFactCount,
    int RolledUpFactCount,
    int RolledUpPlaceCount,
    IReadOnlyList<RolledUpPlaceView> RolledUpPlaces,
    UntrustedPlaceMapText Untrusted);

public sealed record RolledUpPlaceView(Guid Id, int FactCount, UntrustedPlaceName Untrusted);

public sealed record UntrustedPlaceMapText(string Name, string? ParentPath = null);
