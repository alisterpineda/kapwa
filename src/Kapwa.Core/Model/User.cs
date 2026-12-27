using System.Diagnostics.CodeAnalysis;

using Microsoft.AspNetCore.Identity;

namespace Kapwa.Core.Model;

public class User : IdentityUser<Guid>
{
    public const int UserNameMaxLength = 256;

    public User()
    {
        Id = Guid.CreateVersion7();
    }

    public DateTimeOffset CreatedAt { get; set; }

    public UserRole Role { get; set; } = UserRole.None;

    // The identity provider's name claim as of the last web sign-in, kept to suggest who in the tree the user is.
    public string? FullName { get; set; }

    public static bool IsValidUserName([NotNullWhen(true)] string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= UserNameMaxLength && !name.Any(char.IsControl);
}