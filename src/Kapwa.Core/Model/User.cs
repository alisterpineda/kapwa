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

    public static bool IsValidUserName([NotNullWhen(true)] string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= UserNameMaxLength && !name.Any(char.IsControl);
}