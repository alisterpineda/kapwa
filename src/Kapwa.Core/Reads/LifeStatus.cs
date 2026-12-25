using Kapwa.Core.Model;

namespace Kapwa.Core.Reads;

// Status is living, deceased or unknown. Reason is what it rests on: death, burial, birth or baptism, a fact of the person's
// own; own_fact, child, parent_death or parent, what a birth more than 110 years ago was inferred from; or, for unknown alone,
// no_dates or conflict. Year is the year written in the date of an own fact, or the last year
// that the relative's birth or death can have been; it is null for a death, a burial and an unknown status.
public sealed record LifeStatusView(string Status, string Reason, int? Year);

public static class LifeStatus
{
    public const string Living = "living";
    public const string Deceased = "deceased";

    // Nothing says either way: no death or burial, no counted birth or baptism date, and nothing that puts the birth long
    // ago. Guests and the public are shown such a person as they are shown the living, since the tree cannot say the person is not.
    public const string Unknown = "unknown";
    public const string NoDates = "no_dates";

    // What would put the birth long ago is contradicted by what the person did much later.
    public const string Conflict = "conflict";

    // What a birth long ago is inferred from: another fact of the person's, a child, a parent's death or a parent's own birth.
    public const string OwnFact = "own_fact";
    public const string Child = "child";
    public const string ParentDeath = "parent_death";
    public const string Parent = "parent";

    // The own facts that date a birth, and so the reasons a birth is recorded for and not inferred.
    public static readonly string?[] OwnBirthTypes = [Vocabulary.Birth, Vocabulary.Baptism];

    public static readonly IReadOnlyList<string> Statuses = [Living, Deceased, Unknown];

    public static readonly string StatusTerms = string.Join(", ", Statuses);

    // A person is that many years past the latest day they can have been born before they are taken to be deceased.
    public const int YearsToPresumedDeath = 110;

    public static DateOnly Cutoff(DateOnly today) => today.AddYears(-YearsToPresumedDeath);

    // ReadQueries.LifeStatuses gives the same status in a query. A person with no row has nothing worked out, so is unknown.
    public static LifeStatusView Of(PersonLife? life, DateOnly today)
    {
        if (life?.DeathReason is { } death)
        {
            return new LifeStatusView(Deceased, death, null);
        }

        if (life?.BornBy is not { } bornBy || life.BornByReason is not { } reason)
        {
            return new LifeStatusView(Unknown, life?.BornByReason ?? NoDates, null);
        }

        if (bornBy < Cutoff(today))
        {
            return new LifeStatusView(Deceased, reason, life.BornByYear);
        }

        return OwnBirthTypes.Contains(reason)
            ? new LifeStatusView(Living, reason, life.BornByYear)
            : new LifeStatusView(Unknown, NoDates, null);
    }
}