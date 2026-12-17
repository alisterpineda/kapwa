using System.Linq.Expressions;

using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

// What the people list is asked for: a name search, the filters, the order and the page. Every filter is optional,
// and the filters together narrow the list; the values of one filter widen it.
public sealed record PersonListQuery(
    string? Text = null,
    IReadOnlyList<string>? Sexes = null,
    IReadOnlyList<string>? Statuses = null,
    IReadOnlyList<string>? Surnames = null,
    IReadOnlyList<string>? NotSurnames = null,
    YearFilter? Born = null,
    YearFilter? Died = null,
    bool? HasUnsourcedFacts = null,
    bool? HasParents = null,
    bool? HasCitations = null,
    string Sort = PersonListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = PersonListQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    public const int MaxSurnames = 50;

    public const string ByName = "name";
    public const string BySex = "sex";
    public const string ByStatus = "status";
    public const string ByBorn = "born";
    public const string ByDied = "died";
    public const string ByCitations = "citations";
    public const string ByUnsourcedFacts = "unsourced";
    public const string ByParents = "parents";
    public const string ByAdded = "added";

    public static readonly IReadOnlyList<string> Sorts = [ByName, BySex, ByStatus, ByBorn, ByDied, ByCitations, ByUnsourcedFacts, ByParents, ByAdded];

    // Reads the query from an address's parameters, each key with its values:
    //   q             the name search
    //   sex, status   one or more values, by comma or repeated: male, female, other, unknown; living, deceased
    //   surname       a surname to keep, repeated for more; surname.not, one to leave out
    //   born, died    before:YEAR, after:YEAR, between:YEAR-YEAR (both inclusive) or unknown
    //   unsourced, parents, citations   has or none
    //   sort          one of Sorts; dir asc or desc, desc by default for added and asc for every other sort
    //   page, pageSize
    // A value that cannot be read is refused rather than ignored.
    public static PersonListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string[] Values(string key) => parameters.TryGetValue(key, out string[]? values) ? values : [];
        string? One(string key) => Values(key) is [.., var last] ? last : null;
        IReadOnlyList<string> Terms(string key) =>
            [.. Values(key).SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct()];

        IReadOnlyList<string> sexes = Terms("sex");
        if (sexes.FirstOrDefault(s => !Vocabulary.Sexes.Contains(s)) is { } badSex)
        {
            throw Refused($"The sex '{badSex}' is not one of: {Vocabulary.SexTerms}.");
        }

        IReadOnlyList<string> statuses = Terms("status");
        if (statuses.FirstOrDefault(s => s is not (Reads.LifeStatus.Living or Reads.LifeStatus.Deceased)) is { } badStatus)
        {
            throw Refused($"The status '{badStatus}' is not one of: living, deceased.");
        }

        string sort = One("sort") ?? ByAdded;
        if (!Sorts.Contains(sort))
        {
            throw Refused($"The sort must be one of: {string.Join(", ", Sorts)}.");
        }

        bool descending = One("dir") switch
        {
            null => sort == ByAdded,
            "asc" => false,
            "desc" => true,
            _ => throw Refused("The dir must be asc or desc."),
        };

        string? text = One("q");
        return new PersonListQuery(
            Text: string.IsNullOrWhiteSpace(text) ? null : text,
            Sexes: sexes,
            Statuses: statuses,
            Surnames: SurnameList(Values("surname"), "surname"),
            NotSurnames: SurnameList(Values("surname.not"), "surname.not"),
            Born: YearFilter.Parse(One("born"), "born"),
            Died: YearFilter.Parse(One("died"), "died"),
            HasUnsourcedFacts: Presence(One("unsourced"), "unsourced"),
            HasParents: Presence(One("parents"), "parents"),
            HasCitations: Presence(One("citations"), "citations"),
            Sort: sort,
            Descending: descending,
            Page: Number(One("page"), "page", 1, int.MaxValue) ?? 1,
            PageSize: Number(One("pageSize"), "pageSize", 1, MaxPageSize) ?? DefaultPageSize);
    }

    private static IReadOnlyList<string> SurnameList(string[] values, string key)
    {
        string[] surnames = [.. values.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct()];
        if (surnames.Length > MaxSurnames)
        {
            throw Refused($"At most {MaxSurnames} values can be given for {key}.");
        }

        if (!surnames.All(ListRules.FitsQueryText))
        {
            throw Refused($"A {key} holds at most {TextLimits.Short} characters and no NUL character.");
        }

        return surnames;
    }

    private static bool? Presence(string? value, string key) => value switch
    {
        null => null,
        "has" => true,
        "none" => false,
        _ => throw Refused($"The {key} filter must be has or none."),
    };

    private static int? Number(string? value, string key, int min, int max)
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

    // The text a surname filter's options are narrowed to, from the find parameter; null for none.
    public static string? ParseFind(IReadOnlyDictionary<string, string[]> parameters)
    {
        string? find = parameters.TryGetValue("find", out string[]? values) && values is [.., var last] ? last.Trim() : null;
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

    internal static WriteRejectedException Refused(string message) => new("invalid_value", message);
}

// A filter on a person's birth or death year: Before and After leave out the year given; Between keeps both ends;
// Unknown keeps the people with no year.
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

    internal static YearFilter? Parse(string? value, string key)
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
        return filter ?? throw PersonListQuery.Refused(
            $"The {key} filter must be before:YEAR, after:YEAR, between:YEAR-YEAR with the earlier year first, or unknown.");
    }
}
