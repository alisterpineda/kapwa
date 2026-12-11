namespace Kapwa.Core.Reads;

public sealed record UntrustedMediaText(string? Caption, string? FileName);

// A media item belongs to a citation copy (one page) or to a holding (a whole copy): the other owner's ID is null.
public sealed record MediaView(
    Guid MediaId, Guid? CitationId, Guid? CitationHoldingId, Guid? HoldingId, string ContentType, long ByteSize, string Sha256, UntrustedMediaText Untrusted);

// The stored file's bytes are read only for images small enough to send inline.
public sealed record MediaFile(MediaView View, byte[]? Bytes);
