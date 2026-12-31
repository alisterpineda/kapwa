using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

// What every search and list of the tree asks of the text searched for and of the number of rows wanted.
public static class ListRules
{
    public const int MaxLimit = 50;

    // Whether text a search or list is given to match fits: at most TextLimits.Short characters, and no NUL.
    public static bool FitsQueryText(string text) => text.Length <= TextLimits.Short && !text.Contains('\0');

    public static void CheckQueryText(string text)
    {
        if (!FitsQueryText(text))
        {
            throw new WriteRejectedException("invalid_query", $"The query holds at most {TextLimits.Short} characters and no NUL character.");
        }
    }

    // The query as it is matched against stored search text. A query that is too long, holds a NUL or is blank is refused.
    public static string NormalizeQuery(string query)
    {
        CheckQueryText(query);
        string normalized = TextNormalizer.Normalize(query);
        if (normalized.Length == 0)
        {
            throw new WriteRejectedException("invalid_query", "The query must not be blank.");
        }

        return normalized;
    }

    public static void CheckLimit(int limit, int max = MaxLimit)
    {
        if (limit < 1 || limit > max)
        {
            throw new WriteRejectedException("invalid_value", $"The limit must be from 1 to {max}.");
        }
    }
}