namespace Kapwa.Core.Model;

// An image of a citation, with the repository copy it was taken from when that is known. Its bytes are stored by their SHA-256, as a source file's are.
public class CitationImage : TreeRecord
{
    public Guid CitationId { get; set; }

    public Guid? CitationHoldingId { get; set; }

    public string? FileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Caption { get; set; }

    // The normalised file name, a newline, then the normalised caption.
    public string SearchText { get; set; } = "";
}
