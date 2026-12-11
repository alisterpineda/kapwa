namespace Kapwa.Core.Model;

public class Person : TreeRecord
{
    public required string Sex { get; set; }

    public required string LivingStatus { get; set; }

    // An image on a citation naming this person, shown on their page while the image is live.
    public Guid? PortraitMediaId { get; set; }
}