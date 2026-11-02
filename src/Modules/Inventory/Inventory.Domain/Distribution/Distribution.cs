using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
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
        FamilyId = beneficiaryId;
        WarehouseId = warehouseId;
        DistributionDate = distributionDate;
        Status = DistributionStatus.Draft;
        IssuedByEmployeeId = issuedByEmployeeId;
        Notes = notes;
    }

    public string DistributionNumber { get; private set; } = null!;
    public Guid FamilyId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public DateOnly DistributionDate { get; private set; }
    public DistributionStatus Status { get; private set; }
    public Guid IssuedByEmployeeId { get; private set; }
    public Guid? ProofFileId { get; private set; }
    public string? CancelReason { get; private set; }
    public string? Notes { get; private set; }

    /// <summary>DS-A (A2): the stock this distribution draws from. Invariant: <see cref="Source"/> is
    /// <see cref="DistributionSource.Supplier"/> exactly when <see cref="SourceSupplierId"/> is set.</summary>
    public DistributionSource Source { get; private set; }

    public Guid? SourceSupplierId { get; private set; }

    public static Result<Distribution> Create(
        string distributionNumber, Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, Guid issuedByEmployeeId, string? notes,
        DistributionSource source, Guid? sourceSupplierId)
    {
        Result ensureSourceInvariantResult2 = EnsureSourceInvariant(source, sourceSupplierId);
        if (ensureSourceInvariantResult2.IsFailure)
        {
            return ensureSourceInvariantResult2.Error;
        }

        if (DomainErrors.Blank(distributionNumber))
        {
            return DomainErrors.NumberRequired;
        }

        if (beneficiaryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (issuedByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new Distribution(distributionNumber, beneficiaryId, warehouseId, distributionDate, issuedByEmployeeId, notes, source, sourceSupplierId);
    }

    /// <summary>FR-DST-004: a Draft header is freely editable - the handler checks
    /// <see cref="Status"/> before calling this. DS-A: the source travels with the header.</summary>
    public Result UpdateHeader(
        Guid beneficiaryId, Guid warehouseId, DateOnly distributionDate, string? notes,
        DistributionSource source, Guid? sourceSupplierId)
    {
        Result ensureSourceInvariantResult = EnsureSourceInvariant(source, sourceSupplierId);
        if (ensureSourceInvariantResult.IsFailure)
        {
            return ensureSourceInvariantResult.Error;
        }


        if (beneficiaryId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        FamilyId = beneficiaryId;
        WarehouseId = warehouseId;
        DistributionDate = distributionDate;
        Notes = notes;
        Source = source;
        SourceSupplierId = sourceSupplierId;

        return Result.Success();
    }

    /// <summary>DS-A (A2): a contract violation, like the existing id guards - the validators reject
    /// a mismatched pair with a 400 before it can reach the domain.</summary>
    private static Result EnsureSourceInvariant(DistributionSource source, Guid? sourceSupplierId)
    {
        bool isSupplier = source == DistributionSource.Supplier;
        bool hasSupplier = sourceSupplierId is not null;
        if (isSupplier != hasSupplier)
        {
            return DomainErrors.IdRequired;
        }

        return Result.Success();
    }

    /// <summary>FR-DST-009. BS-A1: no entitlement override any more (the Needs feature is gone).</summary>
    public void Confirm() => Status = DistributionStatus.Confirmed;

    /// <summary>FR-DST-010: mandatory reason, terminal. No separate "cancelled by" column - N1's
    /// own schema (unlike <c>StockReceipt</c>) left this to the audit trail, matching H4's
    /// ChangeTracker-diff precedent; not added here to stay faithful to that schema rather than
    /// silently "fixing" an asymmetry that was never a gap.</summary>
    public Result Cancel(string reason)
    {
        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = DistributionStatus.Cancelled;
        CancelReason = reason;

        return Result.Success();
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
