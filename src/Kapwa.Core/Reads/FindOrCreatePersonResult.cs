namespace Kapwa.Core.Reads;

public sealed record FindOrCreatePersonResult(Guid? BatchId, Guid PersonId, bool Created);