namespace Kapwa.Core.Model;

public class AccessToken
{
    public const int ClientNameMaxLength = 256;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public required string ClientName { get; set; }

    public required string TokenHash { get; set; }

    public TokenScope Scope { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}