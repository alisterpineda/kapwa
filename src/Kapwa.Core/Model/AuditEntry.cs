using System.ComponentModel.DataAnnotations.Schema;

namespace Kapwa.Core.Model;

public class AuditEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid TreeId { get; set; }

    public Guid ActorUserId { get; set; }

    public Guid ClientId { get; set; }

    public required string ClientName { get; set; }

    public DateTimeOffset Timestamp { get; set; }

    public AuditOperationType OperationType { get; set; }

    public Guid BatchId { get; set; }

    public int Sequence { get; set; }

    public required string RecordType { get; set; }

    public Guid RecordId { get; set; }

    public int VersionAfter { get; set; }

    [Column(TypeName = "jsonb")]
    public string? Before { get; set; }

    [Column(TypeName = "jsonb")]
    public string? After { get; set; }
}