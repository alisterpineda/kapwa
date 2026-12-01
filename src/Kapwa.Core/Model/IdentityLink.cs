namespace Kapwa.Core.Model;

public class IdentityLink : TreeRecord
{
    public Guid RecordPersonId { get; set; }

    public Guid PersonId { get; set; }

    public required string Confidence { get; set; }

    public string? Reasoning { get; set; }

    public required string Status { get; set; }
}