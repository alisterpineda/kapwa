using Kapwa.Core.Issues;

namespace Kapwa.Core.Services;

// No kinds keeps every issue.
public sealed record IssueListQuery(
    string? Text = null,
    IReadOnlyList<string>? Kinds = null,
    string State = IssueListQuery.Open,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string Open = "open";
    public const string Dismissed = "dismissed";

    private static readonly string[] States = [Open, Dismissed];

    public static IssueListQuery Parse(IReadOnlyDictionary<string, string[]> parameters) =>
        Of(
            text: ListQuery.Text(parameters),
            kinds: ListQuery.Terms(parameters, "kind"),
            state: ListQuery.One(parameters, "state") ?? Open,
            page: ListQuery.Page(parameters),
            pageSize: ListQuery.PageSize(parameters));

    // The query the values give, checked: a blank text searches for nothing, and maxPageSize is the most issues the caller
    // may take in one page.
    public static IssueListQuery Of(
        string? text = null,
        IReadOnlyList<string>? kinds = null,
        string state = Open,
        int page = 1,
        int pageSize = ListQuery.DefaultPageSize,
        int maxPageSize = ListQuery.MaxPageSize)
    {
        if (kinds is not null && !kinds.All(IssueKinds.All.Contains))
        {
            throw ListQuery.Refused($"The kind must be one of: {string.Join(", ", IssueKinds.All)}.");
        }

        if (!States.Contains(state))
        {
            throw ListQuery.Refused($"The state must be one of: {string.Join(", ", States)}.");
        }

        ListQuery.CheckPage(text, page, pageSize, maxPageSize);

        return new IssueListQuery(string.IsNullOrWhiteSpace(text) ? null : text, kinds, state, page, pageSize);
    }
}
