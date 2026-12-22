namespace Kapwa.Core.Reads;

public sealed record SourcePageView(Guid Id, int Version, DateView? Date, UntrustedSourceText Untrusted, IReadOnlyList<HoldingView> Holdings, IReadOnlyList<MediaView> Files, IReadOnlyList<CitationListItem> Citations, bool IsPrivate);