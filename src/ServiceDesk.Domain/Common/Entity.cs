namespace ServiceDesk.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; set; }
}

/// <summary>Timestamps are filled automatically by the persistence layer (UTC).</summary>
public interface IHasTimestamps
{
    DateTime CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}
