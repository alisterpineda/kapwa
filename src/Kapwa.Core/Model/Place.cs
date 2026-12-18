namespace Kapwa.Core.Model;

public class Place : TreeRecord
{
    public required string Name { get; set; }

    public Guid? ParentPlaceId { get; set; }

    public string? Notes { get; set; }

    public string SearchText { get; set; } = "";

    public Guid? MergedIntoPlaceId { get; set; }
}