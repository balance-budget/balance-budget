namespace Balance.Data.Entities;

/// <summary>
/// Audit timestamps, stamped by <see cref="BalanceDbContext"/> on save: both on insert (unless
/// already set), <see cref="UpdatedAt"/> on every update.
/// </summary>
public abstract class BaseEntity
{
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; set; }
}

public abstract class BaseEntity<TId> : BaseEntity
    where TId : struct
{
    public TId Id { get; init; }
}
