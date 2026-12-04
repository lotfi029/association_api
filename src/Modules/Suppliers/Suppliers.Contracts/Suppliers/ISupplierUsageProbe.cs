namespace Suppliers.Contracts;

/// <summary>
/// RVF / PNK D13: another module's live documents that name a supplier, each under the rule (<see cref="SupplierFeatures"/>)
/// that put the supplier there. A supplier update that changes its type is refused while any live document's rule doesn't
/// allow the new type. Numbers only, org-wide.
/// </summary>
public interface ISupplierUsageProbe
{
    Task<IReadOnlyList<SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default);
}

public sealed record SupplierUsage(string Feature, string Number);
