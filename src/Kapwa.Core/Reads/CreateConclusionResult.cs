namespace Kapwa.Core.Reads;

public sealed record CreateConclusionResult(Guid BatchId, string Kind, Guid Id, Guid? NameId);