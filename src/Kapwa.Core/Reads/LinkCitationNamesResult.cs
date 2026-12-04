namespace Kapwa.Core.Reads;

public sealed record LinkCitationNamesResult(Guid? BatchId, IReadOnlyList<Guid> CitationNameIds);