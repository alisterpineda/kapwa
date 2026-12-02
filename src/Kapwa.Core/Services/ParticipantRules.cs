using Kapwa.Core.Batches;

namespace Kapwa.Core.Services;

// The participant-list rules that the facts of a bundle and the facts of a conclusion share. The subject starts each message, as in "Fact 2" or "A fact".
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

    // A marriage has two participants, both spouses and not the same one twice; every other type has exactly one.
    // whoOf gives the person a participant stands for.
    public static void RequireParticipants<T, TWho>(
        IReadOnlyList<T> participants, Func<T, string> roleOf, Func<T, TWho> whoOf, string type, string subject)
    {
        if (type == Vocabulary.Marriage)
        {
            if (participants.Count != 2
                || participants.Any(p => roleOf(p) != Vocabulary.Spouse)
                || EqualityComparer<TWho>.Default.Equals(whoOf(participants[0]), whoOf(participants[1])))
            {
                throw new BatchRejectedException(
                    "invalid_participants",
                    $"{subject} is a marriage, so it needs exactly two participants, both with the role spouse and not the same one twice.");
            }

            return;
        }

        if (participants.Count != 1)
        {
            throw new BatchRejectedException("invalid_participants", $"{subject} needs exactly one participant.");
        }
    }
}