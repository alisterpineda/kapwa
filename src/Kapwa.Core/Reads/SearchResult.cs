namespace Kapwa.Core.Reads;

public sealed record SearchResult(string Kind, IReadOnlyList<SearchHit> Results, bool Truncated);

public sealed record SearchHit(Guid Id, string? Sex, string? LivingStatus, Guid? ParentPlaceId, UntrustedSearchHit Untrusted);

// ParentNames is set for a place only: the names of the places it sits in, its parent first and the root last.
public sealed record UntrustedSearchHit(string? NameAsWritten, string? WrittenAs = null, string? WrittenInSourceTitle = null, IReadOnlyList<string>? ParentNames = null, IReadOnlyList<string>? NewNames = null);