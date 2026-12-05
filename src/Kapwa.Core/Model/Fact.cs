namespace Kapwa.Core.Model;

public class Fact : TreeRecord, IDated
{
    public required string Type { get; set; }

    public string? Value { get; set; }

    public string? DateAsWritten { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string? PlaceAsWritten { get; set; }

    public Guid? PlaceId { get; set; }

    public string? Notes { get; set; }

    public int Order { get; set; }
}