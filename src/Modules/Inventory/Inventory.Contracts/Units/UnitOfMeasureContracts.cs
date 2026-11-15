using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Units;

/// <summary>J: <see cref="Code"/> is server-generated (UOM-0001), appended.</summary>
public sealed record UnitOfMeasureSummary(Guid Id, string NameAr, string? Symbol, bool AllowsFractions, bool IsActive, string Code);

public sealed record GetUnitsOfMeasureQuery(bool IncludeInactive) : IQuery<IReadOnlyList<UnitOfMeasureSummary>>;

public sealed record CreateUnitOfMeasureCommand(string NameAr, string? Symbol, bool AllowsFractions) : ICommand<Guid>;

public sealed record UpdateUnitOfMeasureCommand(Guid Id, string NameAr, string? Symbol, bool AllowsFractions) : ICommand;

public sealed record SetUnitOfMeasureActiveCommand(Guid Id, bool IsActive) : ICommand;
