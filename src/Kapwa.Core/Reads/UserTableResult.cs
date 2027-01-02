namespace Kapwa.Core.Reads;

// A page of the admin's users list, whether roles come from the identity provider's groups, and how many users each
// role would match under the search alone.
public sealed record UserTableResult(
    IReadOnlyList<UserTableItem> Results,
    int Total,
    int Page,
    int PageSize,
    bool RolesFromGroups,
    UserListFacets Facets);

// Person is who the user is in the tree, whoever chose it, or null for nobody.
public sealed record UserTableItem(Guid Id, string UserName, string Role, DateTimeOffset CreatedAt, RelatedPersonView? Person);

public sealed record UserListFacets(IReadOnlyDictionary<string, int> Role);
