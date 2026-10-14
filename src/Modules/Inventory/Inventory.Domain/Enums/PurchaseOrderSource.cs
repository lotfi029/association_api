namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7): who raised the purchase order.</summary>
internal enum PurchaseOrderSource : byte
{
    Manual = 1,
    KitchenMealCheck = 2,
    KitchenPlanRelease = 3,

    /// <summary>KX (FR-017.8): the purchase part of one approved kitchen extra (event Source "KitchenExtra").</summary>
    KitchenExtra = 4,
}
