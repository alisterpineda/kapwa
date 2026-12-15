using System.Text.Json.Serialization;

namespace Kapwa.Core.Reads;

public sealed record SearchResult(string Kind, IReadOnlyList<SearchHit> Results, bool Truncated);

// A file hit sets the optional fields ContentType, ByteSize, SourceId and RepositoryIds, and a citation hit sets SourceId; no other kind does, and they stay out of the JSON when null.
public sealed record SearchHit(
    Guid Id,
    string? Sex,
    Guid? ParentPlaceId,
    UntrustedSearchHit Untrusted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ByteSize = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? SourceId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<Guid>? RepositoryIds = null,
    LifeStatusView? LifeStatus = null);

// ParentNames is set for a place only: the names of the places it sits in, its parent first and the root last.
// OriginalFileName, SourceTitle and RepositoryNames are set for a file, and SourceTitle and Locator for a citation; they stay out of the JSON when null.
public sealed record UntrustedSearchHit(
    string? NameAsWritten,
    string? WrittenAs = null,
    string? WrittenInSourceTitle = null,
    IReadOnlyList<string>? ParentNames = null,
    IReadOnlyList<string>? NewNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? OriginalFileName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SourceTitle = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? RepositoryNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Locator = null);
