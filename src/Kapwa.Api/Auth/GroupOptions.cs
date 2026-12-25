using System.Security.Claims;

namespace Kapwa.Api.Auth;

// The identity provider's groups that give a role, bound from the Oidc section. With none of the four
// groups set, roles are set by an admin instead.
public sealed class GroupOptions
{
    public const string Section = "Oidc";

    public string GroupsClaim { get; set; } = "groups";

    public string? AdminGroup { get; set; }

    public string? EditorGroup { get; set; }

    public string? ViewerGroup { get; set; }

    public string? GuestGroup { get; set; }

    public bool Configured =>
        !string.IsNullOrWhiteSpace(AdminGroup)
        || !string.IsNullOrWhiteSpace(EditorGroup)
        || !string.IsNullOrWhiteSpace(ViewerGroup)
        || !string.IsNullOrWhiteSpace(GuestGroup);

    public IReadOnlyCollection<string> GroupsOf(ClaimsPrincipal? principal) =>
        principal is null
            ? []
            : principal.FindAll(GroupsClaim).Select(c => c.Value).Distinct(StringComparer.Ordinal).ToArray();
}
