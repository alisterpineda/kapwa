namespace Kapwa.Core.Model;

public class Repository : TreeRecord
{
    public required string Name { get; set; }

    public string? Notes { get; set; }

    public string? Url { get; set; }

    public string SearchText { get; set; } = "";
}