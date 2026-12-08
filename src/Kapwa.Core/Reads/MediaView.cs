namespace Kapwa.Core.Reads;

public sealed record UntrustedCaption(string? Caption);

public sealed record MediaView(Guid MediaId, Guid CitationId, Guid? CitationHoldingId, string ContentType, long ByteSize, string Sha256, UntrustedCaption Untrusted);

public sealed record MediaFile(MediaView View, byte[] Bytes);