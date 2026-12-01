namespace Kapwa.Core.Model;

public class Claim : TreeRecord
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public required string Type { get; set; }

    public string? Value { get; set; }

    public string? DateAsWritten { get; set; }

    public string? PlaceAsWritten { get; set; }

    public string? Informant { get; set; }

    public required string Quality { get; set; }
}