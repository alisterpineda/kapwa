namespace Kapwa.Core.Model;

// A file kept on a source; the holdings it came from are listed by its SourceFileHolding rows.
public class MediaItem : TreeRecord
{
    public Guid SourceId { get; set; }

    // What the file is called in Kapwa: the original file name until someone renames it.
    public string? Name { get; set; }

    // The file's name when it was uploaded, kept as it came and never edited.
    public string? OriginalFileName { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Notes { get; set; }

    // The normalised name, a newline, then the normalised original file name: a search for a file reads this and never matches across the newline.
    public string SearchText { get; set; } = "";
}
