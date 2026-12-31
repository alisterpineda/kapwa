namespace Kapwa.Core.Model;

public class Place : TreeRecord
{
    public required string Name { get; set; }

    public Guid? ParentPlaceId { get; set; }

    public string? Notes { get; set; }

    // Degrees in WGS 84, north and east positive. A place has both or neither.
    public decimal? Latitude { get; set; }

    public decimal? Longitude { get; set; }

    public string SearchText { get; set; } = "";

    public Guid? MergedIntoPlaceId { get; set; }
}