namespace Kapwa.Core.Reads;

// Text that came from records: a file name, a caption, a source title and where in the source an image is.
public sealed record UntrustedPhotoChoiceText(string? FileName, string? Caption, string SourceTitle, string? Locator);

// One set of bytes a photo can be taken from: Kind is "file" for a file on a source and "citation_image" for an image of a citation, which has the citation's ID.
public sealed record PhotoChoice(string Kind, Guid Id, Guid SourceId, Guid? CitationId, string ContentType, long ByteSize, string Sha256, UntrustedPhotoChoiceText Untrusted);

public sealed record PhotoChoicesResult(IReadOnlyList<PhotoChoice> Choices, bool Truncated);
