namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7): who raised the purchase order.</summary>
internal enum PurchaseOrderSource : byte
{
    Manual = 1,
    KitchenMealCheck = 2,
    KitchenPlanRelease = 3,
}
