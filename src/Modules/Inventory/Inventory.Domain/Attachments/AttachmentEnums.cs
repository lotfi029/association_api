namespace Inventory.Domain.Attachments;

/// <summary>INV3 (ERD §5): what an attachment belongs to - one table for document and lending files
/// (LendingAttachments merged in).</summary>
internal enum AttachmentOwnerType : byte
{
    StockDocument = 1,
    Lending = 2,
    LendingReturn = 3,
    RetirementRequest = 4,
}

internal enum AttachmentKind : byte
{
    Proof = 1,
    Signature = 2,
    Pledge = 3,
    Photo = 4,
    Other = 5,
}
