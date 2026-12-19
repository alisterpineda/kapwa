namespace Kapwa.Core.Services;

// What the citations list is asked for: a text search, the filters, the order and the page.
public sealed record CitationListQuery(
    string? Text = null,
    IReadOnlyList<Guid>? Sources = null,
    IReadOnlyList<Guid>? NotSources = null,
    IReadOnlyList<Guid>? Repositories = null,
    IReadOnlyList<Guid>? NotRepositories = null,
    YearFilter? RecordDate = null,
    bool? HasUnlinked = null,
    bool? HasImages = null,
    string Sort = ListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string BySource = "source";
    public const string ByLocator = "locator";
    public const string ByDate = "date";
    public const string ByNames = "names";
    public const string ByUnlinked = "unlinked";
    public const string ByImages = "images";
    public const string ByAdded = ListQuery.ByAdded;

    public static readonly IReadOnlyList<string> Sorts = [BySource, ByLocator, ByDate, ByNames, ByUnlinked, ByImages, ByAdded];

    // Reads the query from an address's parameters:
    //   q                source title, locator, visible citation names, or words in the transcription or translations
    //   source           source IDs to keep, repeated; source.not, source IDs to leave out
    //   repository       repository IDs of citation copies to keep, repeated; repository.not, to leave out
    //   date             before:YEAR, after:YEAR, between:YEAR-YEAR or unknown
    //   unlinked, images has or none
    //   sort, dir        one of Sorts; desc by default for added, asc for every other sort
    //   page, pageSize
    public static CitationListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return new CitationListQuery(
            Text: ListQuery.Text(parameters),
            Sources: ListQuery.GuidList(parameters, "source"),
            NotSources: ListQuery.GuidList(parameters, "source.not"),
            Repositories: ListQuery.GuidList(parameters, "repository"),
            NotRepositories: ListQuery.GuidList(parameters, "repository.not"),
            RecordDate: YearFilter.Parse(ListQuery.One(parameters, "date"), "date"),
            HasUnlinked: ListQuery.Presence(ListQuery.One(parameters, "unlinked"), "unlinked"),
            HasImages: ListQuery.Presence(ListQuery.One(parameters, "images"), "images"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
