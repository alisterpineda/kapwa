namespace Kapwa.Core.Model;

public class NamePart : TreeRecord
{
    public Guid PersonNameId { get; set; }

    public int Position { get; set; }

    public required string Type { get; set; }

    public required string Value { get; set; }

    // The value as TextNormalizer makes it comparable, so a surname is matched and counted however it is cased or accented.
    public string SearchText { get; set; } = "";
}