namespace Kapwa.Core.Model;

// A file kept on a source; the holdings it came from are listed by its SourceFileHolding rows.
public class MediaItem : TreeRecord
{
    public Guid SourceId { get; set; }

    public string? FileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Caption { get; set; }

    // The normalised file name, a newline, then the normalised caption: a search for a file reads this and never matches across the newline.
    public string SearchText { get; set; } = "";
}
