using BuildingBlocks.Messaging;
using Kitchen.Contracts.Meals;

namespace Kitchen.Contracts.Production;

/// <summary>KS-A2 (P12): cook <see cref="Servings"/> of one meal - a one-line QuickRequest plan released
/// through the same release step as a plan (P13 included). <see cref="StoreWarehouseId"/> picks the store a
/// purchase is for (the kitchen's only store by default; required in legacy mode).</summary>
public sealed record CreateProductionRequestCommand(
    Guid KitchenId, Guid MealId, int Servings, DateOnly ProductionDate, Guid? SponsorSupplierId, Guid? StoreWarehouseId, string? Notes)
    : ICommand<ProductionRequestResult>;

/// <summary>KS-A2 (P12): <see cref="Lines"/> is the P6 availability snapshot the release used (empty when
/// a live request for the plan was reused). <see cref="PurchaseOrderNumber"/> is null in this response:
/// Inventory creates the PO from the outbox event after this transaction commits; the order DTOs carry
/// the number once it exists.</summary>
public sealed record ProductionRequestResult(
    Guid PlanId, string PlanNumber, Guid ProductionOrderId, string ProductionOrderNumber, string Status,
    Guid? MaterialRequestId, string? MaterialRequestNumber, Guid? PurchaseOrderId, string? PurchaseOrderNumber,
    IReadOnlyList<IngredientAvailability> Lines);
