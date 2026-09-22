using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Suppliers;

public sealed record SupplierProductItem(
    Guid Id, Guid SupplierId, Guid ProductId, string? SupplierSku, decimal? LastKnownUnitValue,
    bool IsPreferred, string? Notes, bool IsActive);

/// <summary>design doc §3: the catalogue's two correct directions - "what does this supplier
/// supply" and "who supplies this product".</summary>
public sealed record GetSupplierProductsBySupplierQuery(Guid SupplierId) : IQuery<IReadOnlyList<SupplierProductItem>>;

public sealed record GetSupplierProductsByProductQuery(Guid ProductId) : IQuery<IReadOnlyList<SupplierProductItem>>;

public sealed record LinkSupplierProductCommand(
    Guid SupplierId, Guid ProductId, string? SupplierSku, decimal? LastKnownUnitValue, string? Notes) : ICommand<Guid>;

public sealed record UnlinkSupplierProductCommand(Guid Id) : ICommand;

/// <summary>Setting a product's preferred supplier clears any other preferred link for the same
/// product in the same transaction - the partial unique index on <c>SupplierProducts.ProductId</c>
/// (<c>WHERE IsPreferred AND IsActive</c>) will not let both stand, which is the point (design
/// doc §3).</summary>
public sealed record SetPreferredSupplierCommand(Guid Id) : ICommand;
