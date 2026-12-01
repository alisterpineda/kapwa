namespace Kapwa.Core.Reads;

public sealed record SourceBundleResult(Guid? BatchId, Guid SourceId, Guid CitationId, bool Created, IReadOnlyList<RecordPersonId> RecordPersons, IReadOnlyList<Guid> ClaimIds);

public sealed record RecordPersonId(string Ref, Guid Id, Guid? PersonId = null);