using Inventory.Domain.Enums;
using SharedKernel;

namespace Inventory.Domain.Distribution;

/// <summary>FR-DST-001..007. <see cref="IssuedByEmployeeId"/> is a bare <c>Guid</c>, no
/// navigation to Hr (FR-INT-INV-001). <see cref="ProofFileId"/> stays a bare, unconstrained
/// <c>Guid?</c> in N1 - plan §2.3's "Inventory keeps its own proof-file metadata row in
/// <c>inv</c> rather than sharing HR's table" is N7's decision to implement, once proof-of-receipt
/// attachment is actually built; N1 ships schema only and does not add a 27th table for a feature
/// with no handler yet.</summary>
internal sealed class Distribution : Entity, IAuditable
{
    private Distribution()
    {
    }

    private Distribution(string distributionNumber, Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, Guid issuedByEmployeeId, string? notes)
    {
        DistributionNumber = distributionNumber;
        BeneficiaryId = beneficiaryId;
        WarehouseId = warehouseId;
        DistributionDate = distributionDate;
        Status = DistributionStatus.Draft;
        IssuedByEmployeeId = issuedByEmployeeId;
        Notes = notes;
    }

    public string DistributionNumber { get; private set; } = null!;
    public Guid BeneficiaryId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public DateOnly DistributionDate { get; private set; }
    public DistributionStatus Status { get; private set; }
    public Guid IssuedByEmployeeId { get; private set; }
    public Guid? ProofFileId { get; private set; }
    public string? EntitlementOverrideReason { get; private set; }
    public string? CancelReason { get; private set; }
    public string? Notes { get; private set; }

    public static Distribution Create(string distributionNumber, Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, Guid issuedByEmployeeId, string? notes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(distributionNumber);

        if (beneficiaryId == Guid.Empty)
        {
            throw new ArgumentException("Beneficiary id is required.", nameof(beneficiaryId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        if (issuedByEmployeeId == Guid.Empty)
        {
            throw new ArgumentException("Issued-by employee id is required.", nameof(issuedByEmployeeId));
        }

        return new Distribution(distributionNumber, beneficiaryId, warehouseId, distributionDate, issuedByEmployeeId, notes);
    }
}
