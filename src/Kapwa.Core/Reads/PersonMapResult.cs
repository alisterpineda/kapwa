namespace Kapwa.Core.Reads;

// Where the facts of one person took place, as a map draws them. Masked says that the reader is not shown the person, whose
// map then has no stops. UnmappedFactCount is how many facts have a place but neither it nor a place above it has coordinates.
public sealed record PersonMapResult(Guid Id, bool Masked, IReadOnlyList<PersonMapStop> Stops, int UnmappedFactCount, UntrustedName Untrusted);

// One fact of the person at a place, in the order the person's page lists the facts. RecordDate is that of the earliest
// record cited for a state with no date of its own, and EffectiveSortDate what the stop is put in order by, null for an
// undated one. MappedPlace is the place whose coordinates the stop has: the fact's own, or the nearest above it that has
// any, which makes it approximate. MappedPlaceDepth is how many places that one is in. An alternative is a later account
// of something that happens once, such as a second birth, whether or not the first has a stop.
public sealed record PersonMapStop(
    Guid FactId,
    string Type,
    DateView? Date,
    DateView? RecordDate,
    DateOnly? EffectiveSortDate,
    Guid PlaceId,
    Guid MappedPlaceId,
    int MappedPlaceDepth,
    decimal Latitude,
    decimal Longitude,
    bool IsApproximate,
    bool IsOwnFact,
    bool IsAlternative,
    UntrustedPersonMapText Untrusted);

// ParentPath names the places the fact's own place is in, the nearest first.
public sealed record UntrustedPersonMapText(string PlaceName, string? ParentPath, string MappedPlaceName);
