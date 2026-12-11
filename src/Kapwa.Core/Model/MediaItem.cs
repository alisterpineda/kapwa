namespace Kapwa.Core.Model;

public class MediaItem : TreeRecord
{
    // The citation copy this image is a page of, or the holding this file is a whole copy on: exactly one is set.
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