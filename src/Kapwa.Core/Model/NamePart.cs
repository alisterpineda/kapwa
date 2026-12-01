namespace Kapwa.Core.Model;

public class NamePart : TreeRecord
{
    public Guid PersonNameId { get; set; }

    public int Position { get; set; }

    public required string Type { get; set; }

    public required string Value { get; set; }
}