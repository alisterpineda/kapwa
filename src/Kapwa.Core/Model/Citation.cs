namespace Kapwa.Core.Model;

public class Citation : TreeRecord, IDated
{
    public Guid SourceId { get; set; }

    public string? Locator { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string? Notes { get; set; }
}