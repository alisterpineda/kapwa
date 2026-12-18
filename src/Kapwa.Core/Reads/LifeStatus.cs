namespace Kapwa.Core.Reads;

// Status is living, deceased or unknown; Reason is death, burial, birth, baptism or, for unknown alone, no_dates; Year is the counted year behind a birth or baptism reason.
public sealed record LifeStatusView(string Status, string Reason, int? Year);

public sealed record LifeEvidenceRow(Guid PersonId, bool Death, bool Burial, DateOnly? LatestBirth, DateOnly? LatestBaptism);

public static class LifeStatus
{
    public const string Living = "living";
    public const string Deceased = "deceased";

    // Nothing says either way: no death or burial, and no counted birth or baptism date. Viewers and visitors are shown
    // such a person as they are shown the living, since the tree cannot say the person is not.
    public const string Unknown = "unknown";
    public const string NoDates = "no_dates";

    public static readonly IReadOnlyList<string> Statuses = [Living, Deceased, Unknown];

    public static readonly string StatusTerms = string.Join(", ", Statuses);

    // A person is that many years past their latest counted birth or baptism date before they are taken to be deceased.
    public const int YearsToPresumedDeath = 110;

    public static DateOnly Cutoff(DateOnly today) => today.AddYears(-YearsToPresumedDeath);

    public static LifeStatusView Of(LifeEvidenceRow row, DateOnly today)
    {
        if (row.Death)
        {
            return new LifeStatusView(Deceased, Vocabulary.Death, null);
        }

        if (row.Burial)
        {
            return new LifeStatusView(Deceased, Vocabulary.Burial, null);
        }

        // The latest counted date decides; a birth wins a tie with a baptism.
        (DateOnly Date, string Reason)? latest = null;
        if (row.LatestBirth is { } birth)
        {
            latest = (birth, Vocabulary.Birth);
        }

        if (row.LatestBaptism is { } baptism && (latest is null || baptism > latest.Value.Date))
        {
            latest = (baptism, Vocabulary.Baptism);
        }

        if (latest is not { } decided)
        {
            return new LifeStatusView(Unknown, NoDates, null);
        }

        return new LifeStatusView(decided.Date < Cutoff(today) ? Deceased : Living, decided.Reason, decided.Date.Year);
    }
}
