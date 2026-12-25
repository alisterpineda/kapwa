namespace Kapwa.Core.Model;

public class Source : TreeRecord, IDated
{
    public required string Title { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string? Notes { get; set; }

    // Hidden from the public and guests, with its citations and files; only viewers, editors and admins read it.
    public bool IsPrivate { get; set; }

    public string SearchText { get; set; } = "";
}