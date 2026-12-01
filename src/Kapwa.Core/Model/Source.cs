namespace Kapwa.Core.Model;

public class Source : TreeRecord
{
    public required string Title { get; set; }

    public string? TemplateKey { get; set; }

    public string? Fields { get; set; }
}