namespace Kapwa.Core.Model;

public class Association : TreeRecord
{
    public Guid FromPersonId { get; set; }

    public Guid ToPersonId { get; set; }

    public required string Role { get; set; }

    public string? Notes { get; set; }

    public int Order { get; set; }
}
