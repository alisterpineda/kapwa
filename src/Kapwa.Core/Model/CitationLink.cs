namespace Kapwa.Core.Model;

public class CitationLink : TreeRecord
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public Guid? FactId { get; set; }

    public Guid? RelationshipId { get; set; }

    public string? Quote { get; set; }

    public string? Note { get; set; }

    // Whether the load that wrote this link also created the fact or relationship it cites.
    public bool CreatedTarget { get; set; }
}