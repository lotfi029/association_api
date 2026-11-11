using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Products;

/// <summary>UOM: <see cref="UnitOfMeasureId"/> is the item's optional DEFAULT unit (a movement line chooses its own).</summary>
public sealed record ProductSummary(
    Guid Id, string Sku, string NameAr, Guid CategoryId, Guid? UnitOfMeasureId,
    bool IsBatchTracked, int? ShelfLifeDays, string? Description, bool IsActive, bool IsLendable = false, int? DefaultLoanDays = null);

public sealed record MinimumStockLevelItem(Guid ProductId, Guid WarehouseId, decimal MinimumQuantity);

public sealed record GetProductsQuery(bool IncludeInactive, Guid? CategoryId, int? Page = null, int? PageSize = null, bool IncludeSubcategories = true) : IQuery<IReadOnlyList<ProductSummary>>;

/// <summary>FR §4: <see cref="Sku"/> is server-generated (<c>SKU_00001</c>) when null/blank, or
/// entered by hand where the donor's code is meaningful.</summary>
public sealed record CreateProductCommand(
    string? Sku, string NameAr, Guid CategoryId, Guid? UnitOfMeasureId,
    bool IsBatchTracked, int? ShelfLifeDays, string? Description) : ICommand<Guid>;

public sealed record UpdateProductCommand(
    Guid Id, string NameAr, Guid CategoryId, Guid? UnitOfMeasureId,
    int? ShelfLifeDays, string? Description) : ICommand;

public sealed record SetProductActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record SetMinimumStockLevelCommand(Guid ProductId, Guid WarehouseId, decimal MinimumQuantity) : ICommand;

public sealed record GetMinimumStockLevelsQuery(Guid ProductId) : IQuery<IReadOnlyList<MinimumStockLevelItem>>;
