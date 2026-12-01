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

    // A marriage has two principals, both spouses and not the same one twice; every other type has exactly one principal.
    // whoOf gives the record-person or person a participant stands for.
    public static void RequirePrincipals<T, TWho>(
        IReadOnlyList<T> participants, Func<T, bool> isPrincipal, Func<T, string> roleOf, Func<T, TWho> whoOf, string type, string subject)
    {
        if (type == Vocabulary.Marriage)
        {
            List<T> principals = participants.Where(isPrincipal).ToList();
            if (principals.Count != 2
                || principals.Any(p => roleOf(p) != Vocabulary.Spouse)
                || EqualityComparer<TWho>.Default.Equals(whoOf(principals[0]), whoOf(principals[1])))
            {
                throw new BatchRejectedException(
                    "invalid_participants",
                    $"{subject} is a marriage, so it needs exactly two principal participants, both with the role spouse and not the same one twice.");
            }

            return;
        }

        if (participants.Count(isPrincipal) != 1)
        {
            throw new BatchRejectedException("invalid_participants", $"{subject} needs exactly one principal participant.");
        }
    }
}