using SharedKernel;

namespace Inventory.Domain.Suppliers;

/// <summary>
/// The supplier-product catalogue - what a supplier <b>can</b> supply (master data), distinct
/// from <c>ProductBatch.SupplierId</c>, which is what a supplier <b>did</b> supply (history).
/// Neither replaces the other (design doc §3). The preferred-supplier rule
/// (<see cref="IsPreferred"/>) is enforced by a partial unique index on <c>ProductId</c>, not
/// application code - setting a second preferred supplier for a product must clear the first in
/// the same transaction (N3).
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
