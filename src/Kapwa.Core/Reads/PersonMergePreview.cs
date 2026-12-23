namespace Kapwa.Core.Reads;

// What merging a person into another would do: both people as they are, the version of them the answer was worked out from, what
// they differ in, the ties between them that would be removed, and what would move or be combined.
public sealed record PersonMergePreview(
    PersonView Person, PersonView Into, string Fingerprint, PersonMergeDifferences Differences,
    PersonMergeTies Removed, IReadOnlyList<Guid> CitationIdsNamingBoth, PersonMergeMoves Moved, PersonMergeCombined Combined);

// Facts holds each fact type whose preferred fact differs, in the order birth, baptism, death, burial.
public sealed record PersonMergeDifferences(bool Sex, bool Photo, bool Name, bool Notes, IReadOnlyList<PersonMergeFactChoice> Facts);

public sealed record PersonMergeFactChoice(string Type, Guid PersonFactId, Guid IntoFactId);

public sealed record PersonMergeTies(IReadOnlyList<Guid> RelationshipIds, IReadOnlyList<Guid> FactIds, IReadOnlyList<Guid> AssociationIds);

// Citations and ResearchNotes count each citation that names the person and each note that links to them once.
public sealed record PersonMergeMoves(int Facts, int Relationships, int Associations, int Names, int ExternalIds, int Citations, int ResearchNotes);

public sealed record PersonMergeCombined(int Facts, int Relationships, int Associations);
