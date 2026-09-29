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

    /// <summary>Finance F6: the kitchen picker on a Kitchen-fund document - a name search (the B1 <c>LikePattern</c>
    /// escaping), at most <paramref name="take"/> rows, ordered by name. <paramref name="activeOnly"/> is the only
    /// active filter; ids-mode callers use <see cref="GetAsync"/>, which never filters, so an inactive kitchen still
    /// resolves on an existing document.</summary>
    Task<IReadOnlyList<KitchenRef>> SearchAsync(string? search, int take, bool activeOnly, CancellationToken ct = default);
}

public sealed record KitchenRef(Guid Id, string NameAr, string? NameEn, bool IsActive);
