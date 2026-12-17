namespace Kapwa.Core.Services;

public sealed record SourceListQuery(
    string? Text = null,
    IReadOnlyList<Guid>? Repositories = null,
    IReadOnlyList<Guid>? NotRepositories = null,
    YearFilter? Date = null,
    bool? HasCitations = null,
    bool? HasFiles = null,
    string Sort = ListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string ByTitle = "title";
    public const string ByDate = "date";
    public const string ByRepositories = "repositories";
    public const string ByCitations = "citations";
    public const string ByFiles = "files";
    public const string ByAdded = ListQuery.ByAdded;

    public static readonly IReadOnlyList<string> Sorts = [ByTitle, ByDate, ByRepositories, ByCitations, ByFiles, ByAdded];

    public static SourceListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return new SourceListQuery(
            Text: ListQuery.Text(parameters),
            Repositories: ListQuery.GuidList(parameters, "repository"),
            NotRepositories: ListQuery.GuidList(parameters, "repository.not"),
            Date: YearFilter.Parse(ListQuery.One(parameters, "date"), "date"),
            HasCitations: ListQuery.Presence(ListQuery.One(parameters, "citations"), "citations"),
            HasFiles: ListQuery.Presence(ListQuery.One(parameters, "files"), "files"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
