using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

/// <summary>D12: a warehouse category. <see cref="OutsideMainStock"/> («خارج المخزون الرئيسي») keeps its warehouses out of
/// the main lists, the dashboard and the reports unless named. <see cref="IsGeneral"/> marks the seeded «عام».</summary>
public sealed record WarehouseCategorySummary(
    Guid Id, string Code, string NameAr, bool OutsideMainStock, string? Notes, int SortOrder, bool IsActive, bool IsGeneral,
    int WarehouseCount);

public sealed record GetWarehouseCategoriesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<WarehouseCategorySummary>>;

/// <summary>D12: the code is server-generated (<c>WC-0001</c>); no order = last.</summary>
public sealed record CreateWarehouseCategoryCommand(string NameAr, bool OutsideMainStock, string? Notes, int? SortOrder = null) : ICommand<Guid>;

public sealed record UpdateWarehouseCategoryCommand(Guid Id, string NameAr, bool OutsideMainStock, string? Notes) : ICommand;

public sealed record SetWarehouseCategoryActiveCommand(Guid Id, bool IsActive) : ICommand;
