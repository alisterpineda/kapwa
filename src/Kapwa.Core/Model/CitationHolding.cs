namespace Kapwa.Core.Model;

public class CitationHolding : TreeRecord
{
    public Guid CitationId { get; set; }

    public Guid HoldingId { get; set; }

    public string? Locator { get; set; }

    public string? Url { get; set; }
}
