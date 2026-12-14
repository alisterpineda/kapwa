namespace Kapwa.Core.Model;

public static class UserRoles
{
    // The lowercase name a role travels under, since the API serializes enums as numbers.
    public static string Wire(UserRole role) => role.ToString().ToLowerInvariant();
}
