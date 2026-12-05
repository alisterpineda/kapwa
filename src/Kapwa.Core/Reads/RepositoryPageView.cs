namespace Kapwa.Core.Reads;

public sealed record RepositoryPageView(Guid Id, int Version, UntrustedRepositoryText Untrusted, IReadOnlyList<RepositorySourceView> Sources);

public sealed record UntrustedRepositoryText(string Name, string? Notes, string? Url);

public sealed record RepositorySourceView(Guid SourceId, Guid HoldingId, UntrustedRepositorySourceText Untrusted);

public sealed record UntrustedRepositorySourceText(string Title, string? Note, string? Url);
