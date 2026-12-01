namespace Kapwa.Core.Model;

public class ClaimParticipant : TreeRecord
{
    public Guid ClaimId { get; set; }

    public Guid RecordPersonId { get; set; }

    public required string Role { get; set; }

    public string? RoleAsWritten { get; set; }

    public bool IsPrincipal { get; set; }

    public int Position { get; set; }
}