namespace Kapwa.Core.Model;

// A translation of a citation's transcription into one language. TranscriptionRevision is the citation's when this was last saved.
public class CitationTranslation : TreeRecord
{
    public Guid CitationId { get; set; }

    public required string Language { get; set; }

    public required string Text { get; set; }

    public string SearchText { get; set; } = "";

    public int TranscriptionRevision { get; set; }
}
