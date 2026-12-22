namespace Kapwa.Core.Reads;

// The citations that already have a copy at a link a write gives, as a citation_exists refusal lists them.
public sealed record CitationsAtLink(IReadOnlyList<CitationAtLink> Citations);

public sealed record CitationAtLink(Guid CitationId, Guid SourceId, UntrustedCitationAtLink Untrusted);

public sealed record UntrustedCitationAtLink(string SourceTitle, string? Locator, IReadOnlyList<string> Names);
