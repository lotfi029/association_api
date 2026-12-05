namespace Kitchen.Domain.Enums;

/// <summary>KX (FR-017.3): an extra is either a material the meal's recipe doesn't have, or more of one it has -
/// decided at create from the meal's active recipe. Stored as a byte; append only.</summary>
internal enum ExtraKind : byte
{
    OutsideRecipe = 1,
    RecipeIncrease = 2,
}

/// <summary>KX (FR-017.2b, X-D7): the reason category - required, with no default. Append only.</summary>
internal enum ExtraReason : byte
{
    SponsorTaste = 1,
    MoreBeneficiaries = 2,
    RecipeShortfall = 3,
    Packaging = 4,
    Other = 5,
}

/// <summary>KX (FR-017.6, X-D6): charged to the production (in the meal cost) or to general kitchen expense
/// (consumed, reported, kept out of the meal cost - X-D19). Append only.</summary>
internal enum ExtraCharge : byte
{
    Production = 1,
    KitchenOverhead = 2,
}

/// <summary>KX: the extra's own state. Approved is the working state (its request, PO and order line exist);
/// Rejected and Cancelled are final. Append only.</summary>
internal enum ExtraStatus : byte
{
    // Plan A1 (2026-12-05): extras need no approval - PendingApproval (1) and Rejected (3) are gone, their rows deleted.
    Approved = 2,
    Cancelled = 4,
}

/// <summary>KX (X-D20, C5/C7): what happened to the extra's purchase part, when it didn't simply arrive.
/// Null = nothing unusual. Append only.</summary>
internal enum ExtraSourceStatus : byte
{
    PurchaseCancelled = 1,
    ClosedShort = 2,
    ReceivedAfterClose = 3,
}
