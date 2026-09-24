namespace Kitchen.Contracts;

/// <summary>
/// A read-only, batch-shaped view of kitchens for another module's own write-time existence
/// checks (CLAUDE.md's own rule: "every contract that returns one thing also returns many"),
/// mirroring <c>Inventory.Contracts.IProductDirectory</c>'s exact shape. Implemented
/// <c>internal</c> in <c>Kitchen.Infrastructure</c>, queried <c>AsNoTracking</c>. Consumed by
/// Inventory's own <c>KitchenIssue</c> create handler (K5) to check the target kitchen exists and
/// is active before issuing to it.
/// </summary>
public interface IKitchenDirectory
{
    Task<IReadOnlyList<KitchenRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

public sealed record KitchenRef(Guid Id, string NameAr, string? NameEn, bool IsActive);
