namespace Kapwa.Core.Model;

// A research note's link to one record. Exactly one of the target IDs is set.
public class ResearchNoteLink : TreeRecord
{
    public Guid NoteId { get; set; }

    // What the note's text cites a citation by. Set on a citation link only, and never given to another link of the note.
    public int? Number { get; set; }

    public Guid? PersonId { get; set; }

    public Guid? FactId { get; set; }

    public Guid? RelationshipId { get; set; }

    public Guid? CitationId { get; set; }

    public Guid? SourceId { get; set; }

    public Guid? RepositoryId { get; set; }

    public Guid? LinkedNoteId { get; set; }
}
