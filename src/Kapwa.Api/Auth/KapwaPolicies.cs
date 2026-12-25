using Kapwa.Core.Model;

namespace Kapwa.Api.Auth;

public static class KapwaPolicies
{
    public const string TreeRead = "TreeRead";
    public const string TreeWrite = "TreeWrite";
    public const string AdminOnly = "AdminOnly";

    // The roles that may read and write the tree, comma-separated as [Authorize(Roles = ...)] takes them,
    // so REST and the MCP tools draw on one list.
    public const string ReaderRoles = nameof(UserRole.Guest) + "," + nameof(UserRole.Viewer) + "," + nameof(UserRole.Editor) + "," + nameof(UserRole.Admin);
    public const string WriterRoles = nameof(UserRole.Editor) + "," + nameof(UserRole.Admin);

    // Whether a role is one of the writer roles, for a check made outside a policy or an attribute.
    public static bool CanWrite(UserRole role) => WriterRoles.Split(',').Contains(role.ToString());
}
