namespace Kapwa.Core.Model;

// A titled, optionally dated text about the research: a question, a proof summary, a search or a diary entry.
public class Memo : TreeRecord, IDated
{
    public required string Title { get; set; }

    public string? Text { get; set; }

    // Open or closed, or neither.
    public string? State { get; set; }

    // Hidden from the public and guests; only viewers, editors and admins read it.
    public bool IsPrivate { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string SearchText { get; set; } = "";
}
