namespace Kapwa.Core.Model;

public class ExternalId : TreeRecord
{
    public Guid PersonId { get; set; }

    public required string System { get; set; }

    public required string Value { get; set; }
}
