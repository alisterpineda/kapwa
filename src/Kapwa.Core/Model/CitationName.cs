namespace Kapwa.Core.Model;

public class CitationName : TreeRecord
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public string? NameAsWritten { get; set; }

    public string SearchText { get; set; } = "";

    public string? Notes { get; set; }

    public string NotesSearchText { get; set; } = "";

    public string? Role { get; set; }

    public Guid? PersonId { get; set; }
}