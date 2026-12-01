namespace Kapwa.Core.Model;

public abstract class TreeRecord
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid TreeId { get; set; }

    public int Version { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
}