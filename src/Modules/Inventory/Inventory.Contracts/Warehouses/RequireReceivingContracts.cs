using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Warehouses;

/// <summary>D2: the warehouse's "incoming transfers wait for a receive" flag (moved here from the stock-entry contracts, INV3).</summary>
public sealed record SetWarehouseRequireReceivingCommand(Guid WarehouseId, bool RequireReceiving) : ICommand;
