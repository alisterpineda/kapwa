namespace Kapwa.Core.Model;

// One area of instance settings: its key and its values as JSON text.
public class InstanceSetting : TreeRecord
{
    public required string Key { get; set; }

    public required string Value { get; set; }
}
