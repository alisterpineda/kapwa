namespace Kapwa.Core.Model;

// Two people who may be the same person. The pair has no direction: FirstPersonId is the lower ID.
public class PossibleMatch : TreeRecord
{
    public Guid FirstPersonId { get; set; }

    public Guid SecondPersonId { get; set; }

    // Disproven, or null while it is open.
    public string? Status { get; set; }

    public string? Notes { get; set; }
}
