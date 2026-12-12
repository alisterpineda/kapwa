namespace Kapwa.Core.Model;

public class MediaItem : TreeRecord
{
    // A citation image has the citation it is an image of and maybe the copy it was taken from; a holding file has the holding it is a whole copy on. Exactly one of the citation and the holding is set.
    public Guid? CitationId { get; set; }

    public Guid? CitationHoldingId { get; set; }

    public Guid? HoldingId { get; set; }

    public string? FileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Caption { get; set; }

    // The normalised file name, a newline, then the normalised caption: a search for a file reads this and never matches across the newline.
    public string SearchText { get; set; } = "";
}