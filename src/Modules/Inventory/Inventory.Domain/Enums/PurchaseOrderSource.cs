namespace Inventory.Domain.Enums;

/// <summary>KS-A2 (P7): who raised the purchase order.</summary>
internal enum PurchaseOrderSource : byte
{
    Manual = 1,
    KitchenMealCheck = 2,
    KitchenPlanRelease = 3,

    /// <summary>KX (FR-017.8): the purchase part of one approved kitchen extra (event Source "KitchenExtra").</summary>
    KitchenExtra = 4,

    /// <summary>KV2-K6 (SU-4, V3): the purchase part of a kitchen production line's supply (event Source "KitchenLine",
    /// <c>ExternalRefType = "KitchenLine"</c>, <c>ExternalRefId</c> = the line, or null when the order serves several lines).</summary>
    KitchenLine = 5,

    /// <summary>KD-2: the purchase part of a whole production request, raised at its approval (event Source "KitchenRequest",
    /// <c>ExternalRefType = "KitchenRequest"</c>, <c>ExternalRefId</c> = the request).</summary>
    KitchenRequest = 6,

    /// <summary>NWF (D8, «شراء»): made from family needs; each need it buys for is a <c>PurchaseOrderNeed</c> row.</summary>
    Needs = 7,
}
