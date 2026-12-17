namespace Kapwa.Core.Reads;

// The options a searchable pick-list filter offers (sources, repositories, parent places), most common first,
// each with how many rows would match it with every other filter as it is.
public sealed record ListOptionsResult(IReadOnlyList<ListOption> Options);

public sealed record ListOption(Guid Id, int Count, UntrustedListOption Untrusted);

public sealed record UntrustedListOption(string Label);
