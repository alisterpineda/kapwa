using Kapwa.Core.Batches;

namespace Kapwa.Core.Services;

// What every search and list of the tree asks of the text searched for and of the number of rows wanted.
public static class ListRules
{
    public const int MaxLimit = 50;

    // The query as it is matched against stored search text. A query that is too long, holds a NUL or is blank is refused.
    public static string NormalizeQuery(string query)
    {
        if (query.Length > TextLimits.Short || query.Contains('\0'))
        {
            throw new BatchRejectedException("invalid_query", $"The query holds at most {TextLimits.Short} characters and no NUL character.");
        }

        string normalized = TextNormalizer.Normalize(query);
        if (normalized.Length == 0)
        {
            throw new BatchRejectedException("invalid_query", "The query must not be blank.");
        }

        return normalized;
    }

    public static void CheckLimit(int limit)
    {
        if (limit is < 1 or > MaxLimit)
        {
            throw new BatchRejectedException("invalid_value", $"The limit must be from 1 to {MaxLimit}.");
        }
    }
}
