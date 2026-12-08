namespace Kapwa.Core.Model;

public class MediaItem : TreeRecord
{
    public Guid CitationId { get; set; }

    public Guid? CitationHoldingId { get; set; }

    public required string ContentType { get; set; }

    public long ByteSize { get; set; }

    public required string Sha256 { get; set; }

    public string? Caption { get; set; }
}