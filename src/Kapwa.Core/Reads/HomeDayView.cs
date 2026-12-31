namespace Kapwa.Core.Reads;

// The tree's events whose exact date falls on one day of an earlier year: how many there are, and the first of them, oldest first.
public sealed record HomeDayView(int Total, IReadOnlyList<HomeEventView> Events);

// One event with the people it belongs to, which leaves out the parents a baptism or birth names.
public sealed record HomeEventView(
    Guid FactId, string Type, DateView Date, IReadOnlyList<RelatedPersonView> People, UntrustedPlaceName? Place);
