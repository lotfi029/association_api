using BuildingBlocks.Messaging;

namespace Suppliers.Contracts;

/// <summary><see cref="LastKnownUnitValue"/> is null for a caller without <c>Inventory.Reports.View</c> (association_docs#249).</summary>
public sealed record SupplierProductItem(
    Guid Id, Guid SupplierId, Guid ProductId, string? SupplierSku, decimal? LastKnownUnitValue,
    bool IsPreferred, string? Notes, bool IsActive);

/// <summary>design doc §3: the catalogue's two correct directions - "what does this supplier
/// supply" and "who supplies this product".</summary>
public sealed record GetSupplierProductsBySupplierQuery(Guid SupplierId) : IQuery<IReadOnlyList<SupplierProductItem>>;

public sealed record GetSupplierProductsByProductQuery(Guid ProductId) : IQuery<IReadOnlyList<SupplierProductItem>>;

/// <summary>With no <see cref="LastKnownUnitValue"/>, the pair keeps the price its last link had only when the caller is not shown
/// prices; for a caller who is shown them the link has no price.</summary>
public sealed record LinkSupplierProductCommand(
    Guid SupplierId, Guid ProductId, string? SupplierSku, decimal? LastKnownUnitValue, string? Notes) : ICommand<Guid>;

public sealed record UnlinkSupplierProductCommand(Guid Id) : ICommand;

/// <summary>Setting a product's preferred supplier clears any other preferred link for the same
/// product in the same transaction (N3).</summary>
public sealed record SetPreferredSupplierCommand(Guid Id) : ICommand;
