using BuildingBlocks.Messaging;

namespace Inventory.Contracts.Units;

/// <summary>J: <see cref="Code"/> is server-generated (UOM-0001), appended.</summary>
public sealed record UnitOfMeasureSummary(Guid Id, string NameAr, string? Symbol, bool AllowsFractions, bool IsActive, string Code, int SortOrder);

public sealed record GetUnitsOfMeasureQuery(bool IncludeInactive) : IQuery<IReadOnlyList<UnitOfMeasureSummary>>;

/// <summary>J: <paramref name="SortOrder"/> null = max + 1.</summary>
public sealed record CreateUnitOfMeasureCommand(string NameAr, string? Symbol, bool AllowsFractions, int? SortOrder = null) : ICommand<Guid>;

/// <summary>J: <paramref name="SortOrder"/> null = unchanged.</summary>
public sealed record UpdateUnitOfMeasureCommand(Guid Id, string NameAr, string? Symbol, bool AllowsFractions, int? SortOrder = null) : ICommand;

public sealed record SetUnitOfMeasureActiveCommand(Guid Id, bool IsActive) : ICommand;
