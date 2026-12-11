namespace Kapwa.Core.Reads;

public sealed record HoldingView(Guid Id, Guid RepositoryId, UntrustedHoldingText Untrusted, IReadOnlyList<MediaView> Files);

public sealed record UntrustedHoldingText(string RepositoryName, string? Note, string? Url);