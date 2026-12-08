namespace Kapwa.Core.Model;

public class Citation : TreeRecord, IRecordDated
{
    public Guid SourceId { get; set; }

    public string? Locator { get; set; }

    public string? Book { get; set; }

    public string? Folio { get; set; }

    public string? FolioSide { get; set; }

    public string? EntryNumber { get; set; }

    public string? Film { get; set; }

    public string? ImageNumber { get; set; }

    public string? Url { get; set; }

    public DateOnly? AccessDate { get; set; }

    public string? DateAsWritten { get; set; }

    public string? Date { get; set; }

    public DateOnly? SortDate { get; set; }

    public DateOnly? SortDateEnd { get; set; }

    public string? DateQualifier { get; set; }

    public string Calendar { get; set; } = Vocabulary.Gregorian;

    public string? Notes { get; set; }
}