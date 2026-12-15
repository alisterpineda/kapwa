namespace Kapwa.Core.Reads;

// Status is living or deceased; Reason is death, burial, birth, baptism or no_dates; Year is the counted year behind a birth or baptism reason.
public sealed record LifeStatusView(string Status, string Reason, int? Year);

public sealed record LifeEvidenceRow(Guid PersonId, bool Death, bool Burial, DateOnly? LatestBirth, DateOnly? LatestBaptism);

public static class LifeStatus
{
    public const string Living = "living";
    public const string Deceased = "deceased";
    public const string NoDates = "no_dates";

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
            return new LifeStatusView(Living, NoDates, null);
        }

        return new LifeStatusView(decided.Date < Cutoff(today) ? Deceased : Living, decided.Reason, decided.Date.Year);
    }
}
