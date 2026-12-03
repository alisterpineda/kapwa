namespace Kapwa.Core.Reads;

public sealed record PlacePageView(Guid Id, int Version, UntrustedPlaceName Untrusted, IReadOnlyList<PlaceView> Ancestors, IReadOnlyList<PlaceView> Children, int FactCount);
