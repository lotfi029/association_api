namespace Inventory.Domain.Enums;

/// <summary>FR-RET-001. FromBeneficiary increases stock; ToSupplier decreases it
/// (BR-INV-003/004).</summary>
internal enum ReturnDirection : byte
{
    FromBeneficiary = 1,
    ToSupplier = 2,
}
