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
    int PageSize = ListQuery.DefaultPageSize)
{
    public const int DefaultPageSize = ListQuery.DefaultPageSize;
    public const int MaxPageSize = ListQuery.MaxPageSize;
    public const int MaxSurnames = ListQuery.MaxPickValues;

    public const string ByName = "name";
    public const string BySex = "sex";
    public const string ByStatus = "status";
    public const string ByBorn = "born";
    public const string ByDied = "died";
    public const string ByCitations = "citations";
    public const string ByUnsourcedFacts = "unsourced";
    public const string ByParents = "parents";
    public const string ByAdded = ListQuery.ByAdded;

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
        IReadOnlyList<string> sexes = ListQuery.Terms(parameters, "sex");
        if (sexes.FirstOrDefault(s => !Vocabulary.Sexes.Contains(s)) is { } badSex)
        {
            throw ListQuery.Refused($"The sex '{badSex}' is not one of: {Vocabulary.SexTerms}.");
        }

        IReadOnlyList<string> statuses = ListQuery.Terms(parameters, "status");
        if (statuses.FirstOrDefault(s => s is not (Reads.LifeStatus.Living or Reads.LifeStatus.Deceased)) is { } badStatus)
        {
            throw ListQuery.Refused($"The status '{badStatus}' is not one of: living, deceased.");
        }

        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return new PersonListQuery(
            Text: ListQuery.Text(parameters),
            Sexes: sexes,
            Statuses: statuses,
            Surnames: ListQuery.TextList(parameters, "surname"),
            NotSurnames: ListQuery.TextList(parameters, "surname.not"),
            Born: YearFilter.Parse(ListQuery.One(parameters, "born"), "born"),
            Died: YearFilter.Parse(ListQuery.One(parameters, "died"), "died"),
            HasUnsourcedFacts: ListQuery.Presence(ListQuery.One(parameters, "unsourced"), "unsourced"),
            HasParents: ListQuery.Presence(ListQuery.One(parameters, "parents"), "parents"),
            HasCitations: ListQuery.Presence(ListQuery.One(parameters, "citations"), "citations"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }

    // The text a surname filter's options are narrowed to, from the find parameter; null for none.
    public static string? ParseFind(IReadOnlyDictionary<string, string[]> parameters) => ListQuery.ParseFind(parameters);

    internal static WriteRejectedException Refused(string message) => ListQuery.Refused(message);
}
