namespace Kapwa.Core.Dates;

// The first and last day a written date can mean. Null is unbounded.
public readonly record struct DateSpan(DateOnly? Earliest, DateOnly? Latest);
