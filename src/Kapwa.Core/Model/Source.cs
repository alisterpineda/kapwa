namespace Kapwa.Core.Model;

public class Source : TreeRecord
{
    public required string Title { get; set; }

    public string? Notes { get; set; }

    public string SearchText { get; set; } = "";
}