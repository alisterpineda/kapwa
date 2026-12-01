namespace Kapwa.Core.Model;

public class FactParticipant : TreeRecord
{
    public Guid FactId { get; set; }

    public Guid PersonId { get; set; }

    public required string Role { get; set; }

    public string? RoleAsWritten { get; set; }

    public bool IsPrincipal { get; set; }
}