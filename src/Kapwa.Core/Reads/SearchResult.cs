namespace Kapwa.Core.Reads;

public sealed record SearchResult(string Kind, IReadOnlyList<SearchHit> Results, bool Truncated);

public sealed record SearchHit(Guid Id, string? Sex, string? LivingStatus, Guid? ParentPlaceId, UntrustedSearchHit Untrusted);

public sealed record UntrustedSearchHit(string? NameAsWritten, string? WrittenAs = null, string? WrittenInSourceTitle = null);