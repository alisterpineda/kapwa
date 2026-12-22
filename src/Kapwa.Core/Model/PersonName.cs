namespace Kapwa.Core.Model;

public class PersonName : TreeRecord
{
    public Guid PersonId { get; set; }

    public required string NameAsWritten { get; set; }

    // One of Vocabulary.NameTypes; null when no one has said.
    public string? Type { get; set; }

    public int Order { get; set; }

    public string SortKey { get; set; } = "";

    public string SearchText { get; set; } = "";
}