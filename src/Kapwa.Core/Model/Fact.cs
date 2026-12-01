namespace Kapwa.Core.Model;

public class Fact : TreeRecord
{
    public required string Type { get; set; }

    public string? Value { get; set; }

    public string? DateAsWritten { get; set; }

    public string? PlaceAsWritten { get; set; }
}