namespace Recruitment.Domain.Common;

/// <summary>
/// Common base for domain entities: a stable identity plus a creation timestamp.
/// Equality is by identity (same runtime type and Id), not by field values.
/// </summary>
public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();

    public DateTimeOffset CreatedAtUtc { get; protected set; } = DateTimeOffset.UtcNow;

    public override bool Equals(object? obj) =>
        obj is Entity other && other.GetType() == GetType() && other.Id == Id;

    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}
