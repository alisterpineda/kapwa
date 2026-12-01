namespace Kapwa.Core.Reads;

public sealed record PromoteClaimResult(Guid? BatchId, string ConclusionKind, Guid ConclusionId, Guid SupportLinkId, bool Created);