using SharedKernel;

namespace Suppliers.Domain;

/// <summary>
/// The supplier-product catalogue - what a supplier <b>can</b> supply (master data), distinct
/// from Inventory's own <c>ProductBatch.SupplierId</c>, which is what a supplier <b>did</b>
/// supply (history). Neither replaces the other (design doc §3). The preferred-supplier rule
/// (<see cref="IsPreferred"/>) is enforced by a partial unique index on <c>ProductId</c>, not
/// application code - setting a second preferred supplier for a product must clear the first in
/// the same transaction (N3).
/// <para>
/// <b>split-sup-ben Phase 3:</b> <see cref="ProductId"/> is a bare <see cref="Guid"/> with no
/// navigation property and no database foreign key (dropped by the <c>SPLITSUP</c> migration) -
/// its existence is checked at write time through Inventory's own <c>IProductDirectory</c>
/// contract instead (D-SPL-6).
/// </para>
/// </summary>
internal sealed class SupplierProduct : Entity, IAuditable
{
    private SupplierProduct()
    {
    }

    private SupplierProduct(Guid supplierId, Guid productId, string? supplierSku, decimal? lastKnownUnitValue, bool isPreferred, string? notes)
    {
        SupplierId = supplierId;
        ProductId = productId;
        SupplierSku = supplierSku;
        LastKnownUnitValue = lastKnownUnitValue;
        IsPreferred = isPreferred;
        Notes = notes;
    }

    public Guid SupplierId { get; private set; }
    public Guid ProductId { get; private set; }
    public string? SupplierSku { get; private set; }
    public decimal? LastKnownUnitValue { get; private set; }
    public bool IsPreferred { get; private set; }
    public string? Notes { get; private set; }

    public static SupplierProduct Create(Guid supplierId, Guid productId, string? supplierSku, decimal? lastKnownUnitValue, bool isPreferred, string? notes)
    {
        if (supplierId == Guid.Empty)
        {
            throw new ArgumentException("Supplier id is required.", nameof(supplierId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("Product id is required.", nameof(productId));
        }

        return new SupplierProduct(supplierId, productId, supplierSku, lastKnownUnitValue, isPreferred, notes);
    }

    public void Update(string? supplierSku, decimal? lastKnownUnitValue, string? notes)
    {
        SupplierSku = supplierSku;
        LastKnownUnitValue = lastKnownUnitValue;
        Notes = notes;
    }

    public void SetPreferred(bool isPreferred) => IsPreferred = isPreferred;

    public void Deactivate() => SetActive(false);

    public void Activate() => SetActive(true);
}
