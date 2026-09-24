namespace Inventory.Contracts;

/// <summary>
/// split-sup-ben Phase 3, plan §2. A read-only, batch-shaped view of products for another
/// module's own write-time existence checks (CLAUDE.md's own rule: "every contract that returns
/// one thing also returns many"). Implemented <c>internal</c> in <c>Inventory.Infrastructure</c>,
/// queried <c>AsNoTracking</c>. Used by Suppliers (<c>LinkSupplierProductHandler</c>) and, from
/// Phase 4, Beneficiaries (<c>CreateNeedHandler</c>).
/// </summary>
public interface IProductDirectory
{
    Task<IReadOnlyList<ProductRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default);
}

public sealed record ProductRef(Guid Id, string Sku, string NameAr, string? NameEn, bool IsActive);
