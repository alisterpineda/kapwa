namespace Kapwa.Core.Model;

public class User
{
    public const int UserNameMaxLength = 256;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string UserName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}