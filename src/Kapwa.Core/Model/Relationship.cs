namespace Kapwa.Core.Model;

public class Relationship : TreeRecord
{
    public required string Kind { get; set; }

    public Guid FromPersonId { get; set; }

    public Guid ToPersonId { get; set; }

    public required string RelationshipType { get; set; }

    public string? Status { get; set; }

    public string? Notes { get; set; }

    public int Order { get; set; }
}