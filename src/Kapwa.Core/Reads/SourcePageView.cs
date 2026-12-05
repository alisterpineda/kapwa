namespace Kapwa.Core.Reads;

public sealed record SourcePageView(Guid Id, int Version, DateView? Date, UntrustedSourceText Untrusted, IReadOnlyList<HoldingView> Holdings, IReadOnlyList<CitationListItem> Citations);
