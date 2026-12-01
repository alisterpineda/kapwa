namespace Kapwa.Core.Model;

public class SupportLink : TreeRecord
{
    public Guid ClaimId { get; set; }

    public required string TargetType { get; set; }

    public Guid TargetId { get; set; }

    public required string Stance { get; set; }

    public string? Note { get; set; }
}