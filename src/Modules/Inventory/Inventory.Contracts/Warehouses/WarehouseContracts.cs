using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

public sealed record WarehouseSummary(
    Guid Id, string Code, string NameAr, string? NameEn, string WarehouseType, string? Address, string? Notes, bool IsActive);

public sealed record WarehouseKeeperItem(Guid EmployeeId, DateOnly AssignedOn);

public sealed record GetWarehousesQuery(bool IncludeInactive) : IQuery<IReadOnlyList<WarehouseSummary>>;

public sealed record CreateWarehouseCommand(
    string Code, string NameAr, string? NameEn, string WarehouseType, string? Address, string? Notes) : ICommand<Guid>;

public sealed record UpdateWarehouseCommand(
    Guid Id, string Code, string NameAr, string? NameEn, string WarehouseType, string? Address, string? Notes) : ICommand;

public sealed record SetWarehouseActiveCommand(Guid Id, bool IsActive) : ICommand;

public sealed record GetWarehouseKeepersQuery(Guid WarehouseId) : IQuery<IReadOnlyList<WarehouseKeeperItem>>;

public sealed record AssignWarehouseKeeperCommand(Guid WarehouseId, Guid EmployeeId) : ICommand;

public sealed record RemoveWarehouseKeeperCommand(Guid WarehouseId, Guid EmployeeId) : ICommand;
