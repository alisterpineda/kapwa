using System.Linq.Expressions;

using Kapwa.Core.Writes;

using Microsoft.EntityFrameworkCore.Query;

namespace Kapwa.Core.Services;

// Shared query-parameter parsing, validation, expression composition and ordering for every list endpoint.
public static class ListQuery
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxPickValues = 50;
    public const int OptionLimit = 100;

    public const string ByAdded = "added";

    public static string[] Values(IReadOnlyDictionary<string, string[]> parameters, string key) =>
        parameters.TryGetValue(key, out string[]? values) ? values : [];

    public static string? One(IReadOnlyDictionary<string, string[]> parameters, string key) =>
        Values(parameters, key) is [.., var last] ? last : null;

    public static IReadOnlyList<string> Terms(IReadOnlyDictionary<string, string[]> parameters, string key) =>
        [.. Values(parameters, key).SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct()];

    public static string? Text(IReadOnlyDictionary<string, string[]> parameters)
    {
        string? text = One(parameters, "q");
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static string Sort(
        IReadOnlyDictionary<string, string[]> parameters,
        IReadOnlyList<string> allowed,
        string defaultSort,
        bool defaultDescending,
        out bool descending)
    {
        string sort = One(parameters, "sort") ?? defaultSort;
        if (!allowed.Contains(sort))
        {
            throw Refused($"The sort must be one of: {string.Join(", ", allowed)}.");
        }

        descending = Descending(parameters, sort == defaultSort && defaultDescending);
        return sort;
    }

    public static bool Descending(IReadOnlyDictionary<string, string[]> parameters, bool defaultDescending) =>
        One(parameters, "dir") switch
        {
            null => defaultDescending,
            "asc" => false,
            "desc" => true,
            _ => throw Refused("The dir must be asc or desc."),
        };

    public static int Page(IReadOnlyDictionary<string, string[]> parameters) =>
        Number(One(parameters, "page"), "page", 1, int.MaxValue) ?? 1;

    public static int PageSize(IReadOnlyDictionary<string, string[]> parameters) =>
        Number(One(parameters, "pageSize"), "pageSize", 1, MaxPageSize) ?? DefaultPageSize;

    // Refuses a filter's terms when any of them is not allowed; null, for no filter, passes.
    public static void CheckTerms(IReadOnlyList<string>? terms, string name, IReadOnlyList<string> allowed)
    {
        if (terms is not null && !terms.All(allowed.Contains))
        {
            throw Refused($"The {name} must be one of: {string.Join(", ", allowed)}.");
        }
    }

    // Checks values given one by one, as an MCP tool gives them, rather than parsed from a request's parameters.
    public static void CheckPage(string? text, int page, int pageSize, int maxPageSize)
    {
        if (page < 1)
        {
            throw Refused("The page must be 1 or more.");
        }

        if (pageSize < 1 || pageSize > maxPageSize)
        {
            throw Refused($"The pageSize must be from 1 to {maxPageSize}.");
        }

        if (text is not null)
        {
            ListRules.CheckQueryText(text);
        }
    }

    public static bool? Presence(string? value, string key) => value switch
    {
        null => null,
        "has" => true,
        "none" => false,
        _ => throw Refused($"The {key} filter must be has or none."),
    };

    public static IReadOnlyList<string> TextList(IReadOnlyDictionary<string, string[]> parameters, string key)
    {
        string[] items = [.. Values(parameters, key).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct()];
        if (items.Length > MaxPickValues)
        {
            throw Refused($"At most {MaxPickValues} values can be given for {key}.");
        }

        if (!items.All(ListRules.FitsQueryText))
        {
            throw Refused($"A {key} holds at most {TextLimits.Short} characters and no NUL character.");
        }

        return items;
    }

    public static IReadOnlyList<Guid> GuidList(IReadOnlyDictionary<string, string[]> parameters, string key)
    {
        string[] raw = [.. Values(parameters, key).Select(v => v.Trim()).Where(v => v.Length > 0).Distinct()];
        if (raw.Length > MaxPickValues)
        {
            throw Refused($"At most {MaxPickValues} values can be given for {key}.");
        }

        List<Guid> ids = new(raw.Length);
        foreach (string item in raw)
        {
            if (!Guid.TryParse(item, out Guid id))
            {
                throw Refused($"The {key} value '{item}' is not a valid ID.");
            }

            ids.Add(id);
        }

        return [.. ids.Distinct()];
    }

    public static int? Number(string? value, string key, int min, int max)
    {
        if (value is null)
        {
            return null;
        }

        if (!int.TryParse(value, out int number) || number < min || number > max)
        {
            throw Refused($"The {key} must be a whole number from {min} to {max}.");
        }

        return number;
    }

    // The text a filter's options are narrowed to, from the find parameter; null for none.
    public static string? ParseFind(IReadOnlyDictionary<string, string[]> parameters)
    {
        string? find = One(parameters, "find")?.Trim();
        if (string.IsNullOrEmpty(find))
        {
            return null;
        }

        if (!ListRules.FitsQueryText(find))
        {
            throw Refused($"The find text holds at most {TextLimits.Short} characters and no NUL character.");
        }

        return find;
    }

    public static WriteRejectedException Refused(string message) => new("invalid_value", message);

    // value(row) tested by test, as one expression a query can translate.
    public static Expression<Func<TRow, bool>> Compose<TRow, T>(Expression<Func<TRow, T>> value, Expression<Func<T, bool>> test) =>
        Expression.Lambda<Func<TRow, bool>>(
            ReplacingExpressionVisitor.Replace(test.Parameters[0], value.Body, test.Body),
            value.Parameters);

    // Escapes Postgres LIKE/ILIKE wildcards so a user's % or _ matches literally.
    public static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

    // Orders rows by value with missing rows last in either direction, breaking ties newest first.
    public static IOrderedQueryable<TRow> OrderBy<TRow, TValue>(
        IQueryable<TRow> rows,
        bool descending,
        Expression<Func<TRow, TValue>> value,
        Expression<Func<TRow, bool>>? missing,
        Expression<Func<TRow, DateTimeOffset>> createdAt,
        Expression<Func<TRow, Guid>> id)
    {
        IOrderedQueryable<TRow> ordered = missing is null ? rows.OrderBy(r => 0) : rows.OrderBy(missing);
        ordered = descending ? ordered.ThenByDescending(value) : ordered.ThenBy(value);
        return ordered.ThenByDescending(createdAt).ThenByDescending(id);
    }

    // Orders rows by CreatedAt then Id in either direction.
    public static IOrderedQueryable<TRow> OrderByAdded<TRow>(
        IQueryable<TRow> rows,
        bool descending,
        Expression<Func<TRow, DateTimeOffset>> createdAt,
        Expression<Func<TRow, Guid>> id) =>
        descending
            ? rows.OrderByDescending(createdAt).ThenByDescending(id)
            : rows.OrderBy(createdAt).ThenBy(id);
}

// A filter on a year: Before and After leave out the year given; Between keeps both ends;
// Unknown keeps the rows with no year.
public sealed record YearFilter(string Op, int? From = null, int? To = null)
{
    public const string Before = "before";
    public const string After = "after";
    public const string Between = "between";
    public const string Unknown = "unknown";

    // Whether a year passes, as a query can test it.
    public Expression<Func<int?, bool>> Keeps()
    {
        int? from = From, to = To;
        return Op switch
        {
            Unknown => year => year == null,
            Before => year => year < to,
            After => year => year > from,
            _ => year => year >= from && year <= to,
        };
    }

    public static YearFilter? Parse(string? value, string key)
    {
        if (value is null)
        {
            return null;
        }

        if (value == Unknown)
        {
            return new YearFilter(Unknown);
        }

        string[] parts = value.Split(':', 2);
        int? Year(string text) => int.TryParse(text, out int year) && year is >= 1 and <= 9999 ? year : null;
        YearFilter? filter = parts switch
        {
            [Before, var y] when Year(y) is { } year => new YearFilter(Before, To: year),
            [After, var y] when Year(y) is { } year => new YearFilter(After, From: year),
            [Between, var range] when range.Split('-') is [var a, var b] && Year(a) is { } from && Year(b) is { } to && from <= to =>
                new YearFilter(Between, from, to),
            _ => null,
        };
        return filter ?? throw ListQuery.Refused(
            $"The {key} filter must be before:YEAR, after:YEAR, between:YEAR-YEAR with the earlier year first, or unknown.");
    }
}

// Holds a base row query and named facet filters so facet counts and option endpoints can drop their own facet.
internal sealed class FacetedListing<TRow>(IQueryable<TRow> rows)
{
    public List<(string Facet, Expression<Func<TRow, bool>> Keeps)> Filters { get; } = [];

    public IQueryable<TRow> Matching(params string[] leftOut) =>
        Filters.Where(f => !leftOut.Contains(f.Facet)).Aggregate(rows, (query, filter) => query.Where(filter.Keeps));
}
