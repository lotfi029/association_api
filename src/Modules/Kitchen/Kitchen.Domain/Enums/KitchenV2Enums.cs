namespace Kitchen.Domain.Enums;

/// <summary>KV2 (BRD §5 SE-2): Planned → Active → Closed, or Cancelled (nothing produced).</summary>
internal enum SeasonStatus : byte
{
    Planned = 1,
    Active = 2,
    Closed = 3,
    Cancelled = 4,
}

/// <summary>KV2 (BRD RC-1/RC-3): requirements per serving (qty × servings) or per batch (qty × ceil(servings ÷ batch)).</summary>
internal enum RecipeMode : byte
{
    PerMeal = 1,
    PerBatch = 2,
}

/// <summary>KV2 (BRD ME-1): the unit the shelf life was entered in; stored as hours either way.</summary>
internal enum ShelfLifeUnit : byte
{
    Hours = 1,
    Days = 2,
}

/// <summary>KV2 (BRD OP-3, D7).</summary>
internal enum OperationalPlanStatus : byte
{
    Draft = 1,
    Approved = 2,
    InProgress = 3,
    Completed = 4,
    Closed = 5,
    Cancelled = 6,
}

/// <summary>KV2 (BRD §8.3): the optional missed-reason category; PeriodEnded is the system default.</summary>
internal enum MissedReason : byte
{
    PeriodEnded = 1,
    MaterialsShortage = 2,
    PurchaseDelay = 3,
    StaffShortage = 4,
    KitchenProblem = 5,
    FewerBeneficiaries = 6,
    SponsorChange = 7,
    SeasonEnded = 8,
    Other = 9,
}

/// <summary>KV2 (BRD PQ-6, plan §C.3): stored, with history.</summary>
internal enum ProductionLineStatus : byte
{
    Draft = 1,
    AwaitingMaterials = 2,
    AwaitingPurchase = 3,
    MaterialsRejected = 4,
    Ready = 5,
    PartiallyProduced = 6,
    ToClose = 7,
    Produced = 8,
    ClosedShort = 9,
    Cancelled = 10,

    /// <summary>KPW (2026-12-02): «إنتاج» was pressed; the meal is being cooked. 3, 4, 6, 7 and 9 are no longer written -
    /// LineStatusView maps them on read.</summary>
    InProduction = 11,
}

/// <summary>KV2 (BRD PQ-5): derived from the lines, never stored.</summary>
internal enum ProductionRequestStatus : byte
{
    Draft = 1,
    Approved = 2,
    InProgress = 3,
    Completed = 4,
    PartiallyCompleted = 5,
    Cancelled = 6,
}

/// <summary>KV2 (BRD §18): a run exists only once confirmed (the preview is computed).</summary>
internal enum ProductionRunStatus : byte
{
    Confirmed = 2,
}

/// <summary>KV2 (BRD §12.3, plan §C.2): the line materials balance = Received + FromShared − Returned − Consumed − Wasted − Released.</summary>
internal enum LineMaterialKind : byte
{
    Received = 1,
    FromShared = 2,
    Returned = 3,
    Consumed = 4,
    Wasted = 5,
    Released = 6,

    /// <summary>KV2-K6: a purchase receipt that brought goods in for the line was cancelled in Inventory (−).</summary>
    ReceiptCancelled = 7,
}

/// <summary>KV2 (BRD SU-3).</summary>
internal enum MaterialRequestStatus : byte
{
    Draft = 1,
    Submitted = 2,
    PartiallyFulfilled = 3,
    Fulfilled = 4,
    Rejected = 5,
    Cancelled = 6,
    Closed = 7,
}

/// <summary>KV2 (BRD MD-2): Beneficiaries (named family members), Destination (K6), Bulk (free text).</summary>
internal enum MealDistributionMode : byte
{
    Beneficiaries = 1,
    Bulk = 2,
    Destination = 3,
}

/// <summary>KV2 (BRD MD-3).</summary>
internal enum MealDistributionMethod : byte
{
    Direct = 1,
    Transfer = 2,
}

/// <summary>KV2 (BRD MD-5).</summary>
internal enum MealDistributionStatus : byte
{
    Draft = 1,
    Approved = 2,
    Dispatched = 3,
    Delivered = 4,
    Cancelled = 5,
}

/// <summary>KV2 (BRD MD-1).</summary>
internal enum DestinationType : byte
{
    Branch = 1,
    School = 2,
    Hospital = 3,
    Centre = 4,
    ExternalPoint = 5,
}
