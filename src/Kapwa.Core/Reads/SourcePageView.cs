namespace Kapwa.Core.Reads;

public sealed record SourcePageView(Guid Id, int Version, Guid? DerivedFromSourceId, UntrustedSourceText Untrusted, IReadOnlyList<CitationListItem> Citations);
