namespace Kapwa.Core.Model;

public class Relationship : TreeRecord
{
    public required string Kind { get; set; }

    public Guid FromPersonId { get; set; }

    public Guid ToPersonId { get; set; }

    public required string RelationshipType { get; set; }

    public required string Status { get; set; }
}