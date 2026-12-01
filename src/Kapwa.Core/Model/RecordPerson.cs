namespace Kapwa.Core.Model;

public class RecordPerson : TreeRecord
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public string? NameAsWritten { get; set; }
}