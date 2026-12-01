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

    // A marriage has two principals, both spouses; every other type has exactly one principal.
    public static void RequirePrincipals<T>(
        IReadOnlyList<T> participants, Func<T, bool> isPrincipal, Func<T, string> roleOf, string type, string subject)
    {
        if (type == Vocabulary.Marriage)
        {
            if (participants.Count(isPrincipal) != 2 || participants.Any(p => isPrincipal(p) && roleOf(p) != Vocabulary.Spouse))
            {
                throw new BatchRejectedException(
                    "invalid_participants", $"{subject} is a marriage, so it needs exactly two principal participants, both with the role spouse.");
            }

            return;
        }

        if (participants.Count(isPrincipal) != 1)
        {
            throw new BatchRejectedException("invalid_participants", $"{subject} needs exactly one principal participant.");
        }
    }
}