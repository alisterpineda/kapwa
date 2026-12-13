namespace Kapwa.Core.Reads;

// Notes are on a source file only, and null on a citation image.
public sealed record UntrustedMediaText(string? Name, string? OriginalFileName, string? Notes);

// A media item is a citation image (on a citation, maybe a copy of it) or a source file (on a source, listing the holdings it came from): a citation image has no source and lists no holdings.
public sealed record MediaView(
    Guid MediaId, Guid? CitationId, Guid? CitationHoldingId, Guid? SourceId, IReadOnlyList<Guid> HoldingIds, string ContentType, long ByteSize, string Sha256, UntrustedMediaText Untrusted);

// The stored file's bytes are read only for images small enough to send inline.
public sealed record MediaFile(MediaView View, byte[]? Bytes);
