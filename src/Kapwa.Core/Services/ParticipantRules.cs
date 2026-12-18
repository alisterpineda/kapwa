using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

// The participant-list rules that the facts of a bundle and a fact created on its own share. The subject starts each message, as in "Fact 2" or "A fact".
internal static class ParticipantRules
{
    public static void RequireList<T>(IReadOnlyList<T>? participants, string subject)
        where T : class
    {
        if (participants is null || participants.Contains(null!))
        {
            throw new WriteRejectedException("invalid_participants", $"{subject} needs a list of participants, none of them null.");
        }
    }

    // A type about a pair, such as a marriage, has two participants, both in the type's role and not the same one twice;
    // every other type, an unknown one included, has exactly one. whoOf gives the person a participant stands for.
    public static void RequireParticipants<T, TWho>(
        IReadOnlyList<T> participants, Func<T, string> roleOf, Func<T, TWho> whoOf, string type, string subject)
    {
        if (Vocabulary.FactTypeDefinitionOf(type) is { People: Vocabulary.Pair, Role: var role })
        {
            if (participants.Count != 2
                || participants.Any(p => roleOf(p) != role)
                || EqualityComparer<TWho>.Default.Equals(whoOf(participants[0]), whoOf(participants[1])))
            {
                throw new WriteRejectedException(
                    "invalid_participants",
                    $"{subject} is {Vocabulary.FactTypeWithArticle(type)}, so it needs exactly two participants, both with the role {role} and not the same one twice.");
            }

            return;
        }

        if (participants.Count != 1)
        {
            throw new WriteRejectedException("invalid_participants", $"{subject} needs exactly one participant.");
        }
    }
}