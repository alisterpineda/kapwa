namespace Kapwa.Core.Services;

// States holds the states a note may be in, "none" among them for a note with neither; no states keeps every note.
public sealed record ResearchNoteListQuery(
    string? Text = null,
    IReadOnlyList<string>? States = null,
    Guid? PersonId = null,
    Guid? CitationId = null,
    Guid? SourceId = null,
    Guid? RepositoryId = null,
    string Sort = ListQuery.ByAdded,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string ByTitle = "title";
    public const string ByDate = "date";
    public const string ByAdded = ListQuery.ByAdded;

    public const string NoState = "none";

    public static readonly IReadOnlyList<string> Sorts = [ByAdded, ByTitle, ByDate];

    public static ResearchNoteListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string sort = ListQuery.Sort(parameters, Sorts, ByAdded, defaultDescending: true, out bool descending);
        return Of(
            text: ListQuery.Text(parameters),
            states: ListQuery.Terms(parameters, "state"),
            personId: OneId(parameters, "personId"),
            citationId: OneId(parameters, "citationId"),
            sourceId: OneId(parameters, "sourceId"),
            repositoryId: OneId(parameters, "repositoryId"),
            sort: sort,
            descending: descending,
            page: ListQuery.Page(parameters),
            pageSize: ListQuery.PageSize(parameters));
    }

    // The query the values give, checked: a blank text searches for nothing, and maxPageSize is the most notes the caller may
    // take in one page.
    public static ResearchNoteListQuery Of(
        string? text = null,
        IReadOnlyList<string>? states = null,
        Guid? personId = null,
        Guid? citationId = null,
        Guid? sourceId = null,
        Guid? repositoryId = null,
        string sort = ByAdded,
        bool descending = true,
        int page = 1,
        int pageSize = ListQuery.DefaultPageSize,
        int maxPageSize = ListQuery.MaxPageSize)
    {
        IReadOnlyList<string> allowed = [.. Vocabulary.ResearchNoteStates, NoState];
        if (states is not null && !states.All(allowed.Contains))
        {
            throw ListQuery.Refused($"The state must be one of: {string.Join(", ", allowed)}.");
        }

        if (page < 1)
        {
            throw ListQuery.Refused("The page must be 1 or more.");
        }

        if (pageSize < 1 || pageSize > maxPageSize)
        {
            throw ListQuery.Refused($"The pageSize must be from 1 to {maxPageSize}.");
        }

        if (text is not null)
        {
            ListRules.CheckQueryText(text);
        }

        return new ResearchNoteListQuery(
            string.IsNullOrWhiteSpace(text) ? null : text, states, personId, citationId, sourceId, repositoryId, sort, descending, page, pageSize);
    }

    private static Guid? OneId(IReadOnlyDictionary<string, string[]> parameters, string key) =>
        ListQuery.GuidList(parameters, key) switch
        {
            [] => null,
            [Guid id] => id,
            _ => throw ListQuery.Refused($"Give one {key}."),
        };
}
