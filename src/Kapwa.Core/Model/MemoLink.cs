namespace Kapwa.Core.Model;

// A memo's link to one record. Exactly one of the target IDs is set.
public class MemoLink : TreeRecord
{
    public Guid MemoId { get; set; }

    // What the memo's text cites a citation by. Set on a citation link only, and never given to another link of the memo.
    public int? Number { get; set; }

    public Guid? PersonId { get; set; }

    public Guid? FactId { get; set; }

    public Guid? RelationshipId { get; set; }

    public Guid? CitationId { get; set; }

    public Guid? SourceId { get; set; }

    public Guid? RepositoryId { get; set; }

    public Guid? LinkedMemoId { get; set; }
}
