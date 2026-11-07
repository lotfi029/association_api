namespace Inventory.Domain.Enums;

/// <summary>INV2 plan §2.1: the three movement kinds of a <c>StockEntry</c>.</summary>
internal enum StockEntryType : byte
{
    Receipt = 1,
    Issue = 2,
    Transfer = 3,
}

/// <summary>INV2 plan §2.2: why stock moved. The value ranges follow the type (1-9 Receipt, 10-19 Issue, 20 Transfer);
/// the <c>CK_StockEntries_TypePurpose</c> CHECK constraint enforces the pairing.</summary>
internal enum StockEntryPurpose : byte
{
    Donation = 1,
    Purchase = 2,
    FamilyReturn = 3,
    KitchenReturn = 4,
    Family = 10,
    Kitchen = 11,
    SupplierReturn = 12,
    InternalUse = 13,
    Loss = 14,
    Transfer = 20,
}

/// <summary>INV2 plan §2.3.</summary>
internal enum StockEntryStatus : byte
{
    Draft = 1,
    Submitted = 2,
    InTransit = 3,
    Cancelled = 4,
}

/// <summary>INV2 plan §2.6. Values 1-7 equal <see cref="AdjustmentReason"/>'s, so the S5 migration maps an old
/// adjustment's reason one to one (P5): PhysicalCountDifference → Periodic, DataEntryError → DataEntry.</summary>
internal enum CountReason : byte
{
    Damaged = 1,
    Lost = 2,
    Expired = 3,
    Periodic = 4,
    DataEntry = 5,
    TransitLoss = 6,
    Other = 7,
    Opening = 8,
}

/// <summary>INV2 plan §2.6.</summary>
internal enum StockCountStatus : byte
{
    Draft = 1,
    Submitted = 2,
    Cancelled = 3,
}

/// <summary>INV2 plan §2.1 <c>Attachments.OwnerType</c>.</summary>
internal enum AttachmentOwnerType : byte
{
    StockEntry = 1,
    StockCount = 2,
}

/// <summary>INV2 plan §2.1 <c>Attachments.Kind</c>.</summary>
internal enum AttachmentKind : byte
{
    Proof = 1,
    Signature = 2,
    Other = 3,
}
