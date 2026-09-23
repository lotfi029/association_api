namespace SharedKernel;

public abstract class Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public Guid Id { get; private init; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private init; } = DateTime.UtcNow;
    public DateTime? UpdatedAtUtc { get; private set; }
    protected Entity()
    {
        Id = Guid.CreateVersion7();
        CreatedAtUtc = DateTime.UtcNow;
        IsActive = true;
    }

    protected Entity(Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Entity Id cannot be empty.", nameof(id));
        }

        Id = id;
        CreatedAtUtc = DateTime.UtcNow;
        IsActive = true;
    }

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>Lets a derived entity expose its own domain-meaningful Activate/Deactivate methods.</summary>
    protected void SetActive(bool isActive)
    {
        IsActive = isActive;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    /// <summary>INV-FIX-1/H9. Marks the entity Modified with no other state change, so its own
    /// <c>xmin</c> concurrency token advances on the next <c>SaveChangesAsync</c> - for a header
    /// entity whose own columns a line-table edit doesn't otherwise touch (adding, updating, or
    /// removing a Draft line changes only the line table), so a confirm racing a line edit would
    /// otherwise never see a concurrency conflict: the header's own xmin never moved, even though
    /// what it was confirming did. A derived entity exposes this through its own
    /// domain-meaningful method (e.g. <c>MarkLinesChanged</c>), never called bare from outside
    /// <c>SharedKernel</c>.</summary>
    protected void Touch() => UpdatedAtUtc = DateTime.UtcNow;

    public void AddDomainEvent(IDomainEvent domainEvent) =>
        _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() =>
        _domainEvents.Clear();

    #region Equality

    public override bool Equals(object? obj) =>
        obj is Entity entity && Equals(entity);


    public bool Equals(Entity? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (GetType() != other.GetType())
        {
            return false;
        }

        if (Id == Guid.Empty || other.Id == Guid.Empty)
        {
            return false;
        }

        return Id == other.Id;
    }

    public override int GetHashCode()
        => Id.GetHashCode();

    public static bool operator ==(Entity? left, Entity? right)
    {
        if (left is null)
        {
            return right is null;
        }

        return left.Equals(right);
    }

    public static bool operator !=(Entity? left, Entity? right) => !(left == right);

    #endregion
}
