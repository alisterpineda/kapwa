using System.ComponentModel.DataAnnotations.Schema;

namespace Kapwa.Core.Model;

public class IdempotencyRecord
{
    public const int KeyMaxLength = 512;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public required string ClientId { get; set; }

    public required string Key { get; set; }

    public required string RequestHash { get; set; }

    [Column(TypeName = "jsonb")]
    public required string Response { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}