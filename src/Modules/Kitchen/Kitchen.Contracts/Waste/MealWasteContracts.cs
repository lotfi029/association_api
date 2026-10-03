using BuildingBlocks.Messaging;

namespace Kitchen.Contracts.Waste;

public sealed record MealWasteSummary(Guid Id, string Number, Guid KitchenId, Guid MealBatchId, decimal Quantity, string Reason, Guid? EmployeeId);

public sealed record GetMealWasteQuery(Guid? KitchenId, int? Page = null, int? PageSize = null) : IQuery<IReadOnlyList<MealWasteSummary>>;

/// <summary>Kitchen.MealWaste.Create. Confirmed as soon as it is created - no Draft state (K1's
/// own domain shape). Always carries a real <c>EmployeeId</c>; the automatic
/// <c>MealExpiryWriteOffJob</c> is the only system-authored path (D-KIT-16).</summary>
public sealed record CreateMealWasteCommand(Guid MealBatchId, decimal Quantity, string Reason, string? Notes) : ICommand<Guid>;
