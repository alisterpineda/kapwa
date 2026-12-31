namespace Kapwa.Core.Services;

public sealed record PlaceListQuery(
    string? Text = null,
    IReadOnlyList<Guid>? Parents = null,
    IReadOnlyList<Guid>? NotParents = null,
    bool? HasFacts = null,
    bool? HasChildren = null,
    bool? HasCoordinates = null,
    string Sort = ListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string ByName = "name";
    public const string ByParent = "parent";
    public const string ByFacts = "facts";
    public const string ByPeople = "people";
    public const string ByChildren = "children";
    public const string ByAdded = ListQuery.ByAdded;

    public static readonly IReadOnlyList<string> Sorts = [ByName, ByParent, ByFacts, ByPeople, ByChildren, ByAdded];

    public static PlaceListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return new PlaceListQuery(
            Text: ListQuery.Text(parameters),
            Parents: ListQuery.GuidList(parameters, "parent"),
            NotParents: ListQuery.GuidList(parameters, "parent.not"),
            HasFacts: ListQuery.Presence(ListQuery.One(parameters, "facts"), "facts"),
            HasChildren: ListQuery.Presence(ListQuery.One(parameters, "children"), "children"),
            HasCoordinates: ListQuery.Presence(ListQuery.One(parameters, "coordinates"), "coordinates"),
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
