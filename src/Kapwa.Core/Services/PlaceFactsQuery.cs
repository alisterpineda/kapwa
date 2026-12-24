namespace Kapwa.Core.Services;

// Which of a place's facts to list: Within takes in the places inside it, and Type, when given, keeps the facts of that type.
public sealed record PlaceFactsQuery(
    bool Within = false,
    string? Type = null,
    bool Descending = false,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public static PlaceFactsQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        bool within = ListQuery.One(parameters, "scope") switch
        {
            null or "here" => false,
            "within" => true,
            _ => throw ListQuery.Refused("The scope must be here or within."),
        };
        bool descending = ListQuery.Descending(parameters, defaultDescending: false);
        string? type = ListQuery.One(parameters, "type");
        if (type is not null)
        {
            ListRules.CheckQueryText(type);
        }

        return new PlaceFactsQuery(within, type, descending, ListQuery.Page(parameters), ListQuery.PageSize(parameters));
    }
}
