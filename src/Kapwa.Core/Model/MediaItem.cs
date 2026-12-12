namespace Kapwa.Core.Model;

public class MediaItem : TreeRecord
{
    // A citation image has the citation it is an image of and maybe the copy it was taken from; a source file has the source it is kept on, and the holdings it came from are listed by its SourceFileHolding rows. Exactly one of the citation and the source is set.
    public Guid? CitationId { get; set; }

    public Guid? CitationHoldingId { get; set; }

    public Guid? SourceId { get; set; }

    public string? FileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Caption { get; set; }

    // The normalised file name, a newline, then the normalised caption: a search for a file reads this and never matches across the newline.
    public string SearchText { get; set; } = "";
}