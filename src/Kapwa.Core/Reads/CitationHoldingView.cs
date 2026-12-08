namespace Kapwa.Core.Reads;

// One copy of a citation's source at a repository: the holding it sits on, the repository, its own place and link, and the holding's link.
public sealed record CitationHoldingView(Guid Id, Guid HoldingId, Guid RepositoryId, UntrustedCitationHoldingText Untrusted);

public sealed record UntrustedCitationHoldingText(string RepositoryName, string? Locator, string? Url, string? HoldingUrl);
