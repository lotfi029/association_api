namespace Kitchen.Domain.Enums;

/// <summary>D-KIT-19: <see cref="Cancelled"/> is reachable only from an open state - once
/// <see cref="Produced"/>, an order is never cancelled or reversed. KW-A (K1): a plan-released
/// order moves <see cref="AwaitingMaterials"/> → <see cref="Ready"/> (or
/// <see cref="MaterialsRejected"/>) before it can be produced; a manual order still goes
/// <see cref="Draft"/> → <see cref="Produced"/>.</summary>
internal enum ProductionOrderStatus : byte
{
    Draft = 1,
    Produced = 2,
    Cancelled = 3,
    AwaitingMaterials = 4,
    Ready = 5,
    MaterialsRejected = 6,

    /// <summary>KS-A2 (P11/D7): an ingredient is missing from the kitchen and its store - a purchase
    /// order was raised; the order waits for the purchase before its materials are requested.</summary>
    AwaitingPurchase = 7,
}
