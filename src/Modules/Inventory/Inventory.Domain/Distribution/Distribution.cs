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

    private Distribution(
        string distributionNumber, Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, Guid issuedByEmployeeId, string? notes,
        DistributionSource source, Guid? sourceSupplierId)
    {
        Source = source;
        SourceSupplierId = sourceSupplierId;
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

    /// <summary>DS-A (A2): the stock this distribution draws from. Invariant: <see cref="Source"/> is
    /// <see cref="DistributionSource.Supplier"/> exactly when <see cref="SourceSupplierId"/> is set.</summary>
    public DistributionSource Source { get; private set; }

    public Guid? SourceSupplierId { get; private set; }

    public static Distribution Create(
        string distributionNumber, Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, Guid issuedByEmployeeId, string? notes,
        DistributionSource source, Guid? sourceSupplierId)
    {
        EnsureSourceInvariant(source, sourceSupplierId);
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

        return new Distribution(distributionNumber, beneficiaryId, warehouseId, distributionDate, issuedByEmployeeId, notes, source, sourceSupplierId);
    }

    /// <summary>FR-DST-004: a Draft header is freely editable - the handler checks
    /// <see cref="Status"/> before calling this. DS-A: the source travels with the header.</summary>
    public void UpdateHeader(
        Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, string? notes,
        DistributionSource source, Guid? sourceSupplierId)
    {
        EnsureSourceInvariant(source, sourceSupplierId);

        if (beneficiaryId == Guid.Empty)
        {
            throw new ArgumentException("Beneficiary id is required.", nameof(beneficiaryId));
        }

        if (warehouseId == Guid.Empty)
        {
            throw new ArgumentException("Warehouse id is required.", nameof(warehouseId));
        }

        BeneficiaryId = beneficiaryId;
        WarehouseId = warehouseId;
        DistributionDate = distributionDate;
        Notes = notes;
        Source = source;
        SourceSupplierId = sourceSupplierId;
    }

    /// <summary>DS-A (A2): a contract violation, like the existing id guards - the validators reject
    /// a mismatched pair with a 400 before it can reach the domain.</summary>
    private static void EnsureSourceInvariant(DistributionSource source, Guid? sourceSupplierId)
    {
        bool isSupplier = source == DistributionSource.Supplier;
        bool hasSupplier = sourceSupplierId is not null;
        if (isSupplier != hasSupplier)
        {
            throw new ArgumentException("A supplier id is required exactly when the source is Supplier.", nameof(sourceSupplierId));
        }
    }

    /// <summary>FR-DST-009. <paramref name="entitlementOverrideReason"/> is non-null only when
    /// FR-DST-007's guard was bypassed via <c>Inventory.Distributions.OverrideEntitlement</c> -
    /// <see langword="null"/> is the ordinary, non-overridden path.</summary>
    public void Confirm(string? entitlementOverrideReason)
    {
        Status = DistributionStatus.Confirmed;
        EntitlementOverrideReason = entitlementOverrideReason;
    }

    /// <summary>FR-DST-010: mandatory reason, terminal. No separate "cancelled by" column - N1's
    /// own schema (unlike <c>StockReceipt</c>) left this to the audit trail, matching H4's
    /// ChangeTracker-diff precedent; not added here to stay faithful to that schema rather than
    /// silently "fixing" an asymmetry that was never a gap.</summary>
    public void Cancel(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        Status = DistributionStatus.Cancelled;
        CancelReason = reason;
    }

    /// <summary>FR-DST-005. The metadata row's own lifetime is independent (BR-007) - this only
    /// repoints/clears which row is "current."</summary>
    public void AttachProof(Guid proofFileId) => ProofFileId = proofFileId;

    public void RemoveProof() => ProofFileId = null;
    /// <summary>INV-FIX-1/H9. Called by every add/update/remove of a Draft line - bumps this
    /// header's own xmin (via SharedKernel.Entity.Touch) with no other state change, so a
    /// document-level action (Confirm, Cancel, Dispatch, Receive) that races a line edit sees a
    /// concurrency conflict instead of silently acting on a document whose lines just
    /// changed.</summary>
    public void MarkLinesChanged() => Touch();
}
