namespace Kapwa.Core.Model;

// What the tree says of whether a person has died, worked out from the facts and relationships at the end of each write that
// changes them. It is derived: emptying the table and working it out again gives the same rows. None of it depends on
// today's date, which the reads compare it with.
public class PersonLife
{
    public Guid PersonId { get; set; }

    // The own fact that says the person died, a death or else a burial; null with neither.
    public string? DeathReason { get; set; }

    // The latest day of their deaths, or with none dated, of their burials; null when no date gives one.
    public DateOnly? DiedBy { get; set; }

    // The latest day the person can have been born; null when nothing gives one.
    public DateOnly? BornBy { get; set; }

    // What BornBy rests on: a birth or baptism of their own, or else what it was inferred from. A conflict has no BornBy.
    public string? BornByReason { get; set; }

    // The year to say with the reason: the one written in the date of an own fact, or the last year that the relative's birth or
    // death can have been, which no date need write.
    public int? BornByYear { get; set; }
}