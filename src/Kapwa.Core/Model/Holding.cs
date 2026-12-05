namespace Kapwa.Core.Model;

public class Holding : TreeRecord
{
    public Guid SourceId { get; set; }

    public Guid RepositoryId { get; set; }

    public string? Note { get; set; }

    public string? Url { get; set; }
}
