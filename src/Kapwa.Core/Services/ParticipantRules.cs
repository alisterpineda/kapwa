using Kapwa.Core.Batches;

namespace Kapwa.Core.Services;

// The participant-list rules that claims and facts share. The subject starts each message, as in "Claim 2" or "A fact".
internal static class ParticipantRules
{
    public static void RequireList<T>(IReadOnlyList<T>? participants, string subject)
        where T : class
    {
        if (participants is null || participants.Contains(null!))
        {
            throw new BatchRejectedException("invalid_participants", $"{subject} needs a list of participants, none of them null.");
        }
    }

    public static void RequireOnePrincipal<T>(IReadOnlyList<T> participants, Func<T, bool> isPrincipal, string subject)
    {
        if (participants.Count(isPrincipal) != 1)
        {
            throw new BatchRejectedException("invalid_participants", $"{subject} needs exactly one principal participant.");
        }
    }
}