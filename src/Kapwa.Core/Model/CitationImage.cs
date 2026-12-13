namespace Kapwa.Core.Model;

// An image of a citation, with the repository copy it was taken from when that is known. Its bytes are stored by their SHA-256, as a source file's are.
public class CitationImage : TreeRecord
{
    public Guid CitationId { get; set; }

    public Guid? CitationHoldingId { get; set; }

    // What the image is called in Kapwa: the original file name until someone renames it.
    public string? Name { get; set; }

    // The image's file name when it was uploaded, kept as it came and never edited.
    public string? OriginalFileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    // The normalised name, a newline, then the normalised original file name.
    public string SearchText { get; set; } = "";
}
