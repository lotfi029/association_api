namespace Inventory.Domain.Enums;

/// <summary>FR-DST-003. Only a Confirmed distribution moves stock or appears in beneficiary
/// history.</summary>
internal enum DistributionStatus : byte
{
    Draft = 1,
    Confirmed = 2,
    Cancelled = 3,
}
