namespace Kapwa.Core.Model;

public class ExternalId : TreeRecord
{
    public required string RecordType { get; set; }

    public Guid RecordId { get; set; }

    public required string System { get; set; }

    public required string Value { get; set; }
}