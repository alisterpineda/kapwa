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

    // The record's own words, as written.
    public string? Transcription { get; set; }

    public string TranscriptionSearchText { get; set; } = "";

    // Raised by one each time the transcription changes; a translation stores the revision it was saved against.
    public int TranscriptionRevision { get; set; }

    // Hidden from the public and guests; only viewers, editors and admins read it.
    public bool IsPrivate { get; set; }
}