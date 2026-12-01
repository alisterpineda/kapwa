namespace Kapwa.Core.Links;

public sealed record NewIdentityLink(Guid RecordPersonId, Guid PersonId, string Confidence, string? Reasoning = null);