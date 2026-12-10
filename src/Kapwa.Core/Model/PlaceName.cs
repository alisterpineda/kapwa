namespace Kapwa.Core.Model;

public class PlaceName : TreeRecord
{
    public Guid PlaceId { get; set; }

    public required string Name { get; set; }

    public string SearchText { get; set; } = "";

    public int Order { get; set; }
}
