using Kapwa.Core.Model;
using Kapwa.Core.Writes;

namespace Kapwa.Core.Services;

public sealed record UserListQuery(
    string? Text = null,
    IReadOnlyList<UserRole>? Roles = null,
    string Sort = UserListQuery.ByCreated,
    bool Descending = true,
    int Page = 1,
    int PageSize = ListQuery.DefaultPageSize)
{
    public const string ByName = "name";
    public const string ByRole = "role";
    public const string ByCreated = "created";

    public static readonly IReadOnlyList<string> Sorts = [ByName, ByRole, ByCreated];

    public static UserListQuery Parse(IReadOnlyDictionary<string, string[]> parameters)
    {
        string? text = ListQuery.Text(parameters)?.Trim();
        if (text is not null && !ListRules.FitsQueryText(text))
        {
            throw ListQuery.Refused($"The query holds at most {TextLimits.Short} characters and no NUL character.");
        }

        List<UserRole> roles = [];
        foreach (string term in ListQuery.Terms(parameters, "role"))
        {
            UserRole role = UserRoles.Parse(term)
                ?? throw ListQuery.Refused($"The role '{term}' is not one of: admin, editor, viewer, guest or none.");
            if (!roles.Contains(role))
            {
                roles.Add(role);
            }
        }

        string sort = ListQuery.Sort(parameters, Sorts, ByCreated, defaultDescending: true, out bool descending);
        return new UserListQuery(
            Text: text,
            Roles: roles,
            Sort: sort,
            Descending: descending,
            Page: ListQuery.Page(parameters),
            PageSize: ListQuery.PageSize(parameters));
    }
}
