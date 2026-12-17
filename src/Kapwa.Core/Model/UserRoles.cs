namespace Kapwa.Core.Model;

public static class UserRoles
{
    // The lowercase name a role travels under, since the API serializes enums as numbers.
    public static string Wire(UserRole role) => role.ToString().ToLowerInvariant();

    // The role a wire name stands for; null for a name that is not one.
    public static UserRole? Parse(string? wire) =>
        Enum.GetValues<UserRole>().Cast<UserRole?>().FirstOrDefault(r => Wire(r!.Value) == wire);
}
