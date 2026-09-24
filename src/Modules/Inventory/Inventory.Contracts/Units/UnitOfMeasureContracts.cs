using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Units;

public sealed record UnitOfMeasureSummary(Guid Id, string NameAr, string? NameEn, string? Symbol, bool AllowsFractions, bool IsActive);

public sealed record GetUnitsOfMeasureQuery(bool IncludeInactive) : IQuery<IReadOnlyList<UnitOfMeasureSummary>>;

public sealed record CreateUnitOfMeasureCommand(string NameAr, string? NameEn, string? Symbol, bool AllowsFractions) : ICommand<Guid>;

public sealed record UpdateUnitOfMeasureCommand(Guid Id, string NameAr, string? NameEn, string? Symbol, bool AllowsFractions) : ICommand;

public sealed record SetUnitOfMeasureActiveCommand(Guid Id, bool IsActive) : ICommand;
