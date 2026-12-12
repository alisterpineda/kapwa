namespace Kapwa.Core.Model;

// One holding a source file came from; a file lists each holding its bytes arrived from.
public class SourceFileHolding : TreeRecord
{
    public Guid MediaId { get; set; }

    public Guid HoldingId { get; set; }
}
