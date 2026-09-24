using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Settings;

public sealed record InventorySettingItem(string Key, string Value, string Category, string? Description);

public sealed record GetInventorySettingsQuery : IQuery<IReadOnlyList<InventorySettingItem>>;

public sealed record UpdateInventorySettingCommand(string Key, string Value) : ICommand;
