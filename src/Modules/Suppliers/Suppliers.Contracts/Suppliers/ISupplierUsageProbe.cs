namespace Suppliers.Contracts;

/// <summary>
/// RVF (review, supplier type): another module's live documents that need a supplier to stay a donor (any type but Vendor).
/// Finance implements it (sponsorships that are not Completed or Cancelled). Counts and numbers only, org-wide. A supplier
/// update that would make it a Vendor is refused while any probe returns a number.
/// </summary>
public interface ISupplierUsageProbe
{
    Task<IReadOnlyList<string>> LiveDonorDocumentsAsync(Guid supplierId, CancellationToken ct = default);
}
