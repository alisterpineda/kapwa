namespace Kapwa.Core.Model;

public class Claim : TreeRecord, IDated
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public required string Type { get; set; }

    public string? Value { get; set; }

    public string? DateAsWritten { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string? PlaceAsWritten { get; set; }

    public string? Informant { get; set; }

    public required string Quality { get; set; }
}