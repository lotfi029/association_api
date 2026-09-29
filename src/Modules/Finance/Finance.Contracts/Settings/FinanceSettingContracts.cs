using BuildingBlocks.Messaging;

namespace Finance.Contracts.Settings;

public sealed record FinanceSettingItem(string Key, string Value, string Category, string? Description, DateTimeOffset? ModifiedAt, Guid? ModifiedBy);

public sealed record GetFinanceSettingsQuery : IQuery<IReadOnlyList<FinanceSettingItem>>;

public sealed record UpdateFinanceSettingCommand(string Key, string Value) : ICommand;
