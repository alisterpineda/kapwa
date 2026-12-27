using System.Text.Json.Serialization;

namespace Kapwa.Core.Reads;

// MatchedBy is set by a call of several searches for a person search: externalId when the external ID given was looked for, query when the
// text was. It stays out of the JSON when null.
public sealed record SearchResult(
    string Kind,
    IReadOnlyList<SearchHit> Results,
    bool Truncated,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MatchedBy = null);

// One result for each search of a call, in the order asked.
public sealed record SearchManyResult(IReadOnlyList<SearchResult> Searches);

// A file hit sets the optional fields ContentType, ByteSize, SourceId and RepositoryIds, and a citation hit sets SourceId; no other kind does, and they stay out of the JSON when null.
// Life, the preferred birth and death dates, and Parents, those whose relationship is not disproven, are set for a person, and stay out of the JSON when null.
// Baptism is the preferred baptism's date, set when Life has no birth, and Burial the preferred burial's, set when it has no death.
public sealed record SearchHit(
    Guid Id,
    string? Sex,
    Guid? ParentPlaceId,
    UntrustedSearchHit Untrusted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ByteSize = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SourceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? RepositoryIds = null,
    LifeStatusView? LifeStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LifeDatesView? Life = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<RelatedPersonView>? Parents = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateView? Baptism = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateView? Burial = null);

// ParentNames is set for a place only: the names of the places it sits in, its parent first and the root last.
// OriginalFileName, SourceTitle and RepositoryNames are set for a file, and SourceTitle, Locator and Names, the names it writes, for a citation; they stay out of the JSON when null.
public sealed record UntrustedSearchHit(
    string? NameAsWritten,
    string? WrittenAs = null,
    string? WrittenInSourceTitle = null,
    IReadOnlyList<string>? ParentNames = null,
    IReadOnlyList<string>? NewNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OriginalFileName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceTitle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? RepositoryNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Locator = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Names = null);
