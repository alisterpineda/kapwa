namespace Kapwa.Core.Reads;

public sealed record CreatePersonResult(Guid BatchId, Guid PersonId, Guid NameId);
