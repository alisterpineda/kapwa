namespace Kapwa.Core.Services;

public sealed record RepositoryListQuery(
    string? Text = null,
    bool? HasSources = null,
    bool? HasLink = null,
    string Sort = ListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string ByName = "name";
    public const string BySources = "sources";
    public const string ByAdded = ListQuery.ByAdded;

    public static readonly IReadOnlyList<string> Sorts = [ByName, BySources, ByAdded];

    public static RepositoryListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return new RepositoryListQuery(
            Text: ListQuery.Text(parameters),
            HasSources: ListQuery.Presence(ListQuery.One(parameters, "sources"), "sources"),
            HasLink: ListQuery.Presence(ListQuery.One(parameters, "link"), "link"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
