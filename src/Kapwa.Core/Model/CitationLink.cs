namespace Kapwa.Core.Model;

public class CitationLink : TreeRecord
{
    public Guid CitationId { get; set; }

    public int Position { get; set; }

    public Guid? FactId { get; set; }

    public Guid? RelationshipId { get; set; }

    public Guid? AssociationId { get; set; }

    // Whether the load that wrote this link also created the fact, relationship or association it cites.
    public bool CreatedTarget { get; set; }
}