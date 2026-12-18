namespace Kapwa.Core.Model;

public class Person : TreeRecord
{
    public required string Sex { get; set; }

    // Free text about the person as a whole, the research behind them or what is still to find.
    public string? Notes { get; set; }

    // The framed photo: the key its bytes are stored under, what it was taken from (at most one of the two) and the frame as fractions of that original.
    public string? PhotoKey { get; set; }

    public Guid? PhotoFromMediaId { get; set; }

    public Guid? PhotoFromCitationImageId { get; set; }

    public double? PhotoFrameLeft { get; set; }

    public double? PhotoFrameTop { get; set; }

    public double? PhotoFrameWidth { get; set; }

    public double? PhotoFrameHeight { get; set; }
}