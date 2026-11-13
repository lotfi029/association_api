using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.StockEntries;

/// <summary>
/// INV2 (plan §2.1-§2.3): the one movement document - a Receipt, an Issue or a Transfer, with a Purpose (§2.2) that
/// decides the required warehouses and party. Replaces the nine per-action documents. Party/employee ids are bare
/// Guids into other schemas (no FK, FR-INT-INV-001 / D-SPL-6). The header is validated against the §2.2 matrix here
/// (<see cref="ValidateHeader"/>) and again by the <c>CK_StockEntries_*</c> CHECK constraints.
/// Lifecycle: Draft → Submitted → Cancelled → (amend) new Draft; a two-step transfer goes Draft → InTransit →
/// Submitted. Only a Draft is soft-deleted (<see cref="Entity.IsActive"/> false; BR-007).
/// </summary>
internal sealed class StockEntry : Entity, IAuditable
{
    public const int NumberMaxLength = 30;
    public const int ReasonMaxLength = 500;

    private StockEntry()
    {
    }

    private StockEntry(string number, StockEntryType entryType, StockEntryPurpose purpose, Guid? createdByEmployeeId)
    {
        Number = number;
        EntryType = entryType;
        Purpose = purpose;
        Status = StockEntryStatus.Draft;
        CreatedByEmployeeId = createdByEmployeeId;
    }

    public string Number { get; private set; } = null!;
    public StockEntryType EntryType { get; private set; }
    public StockEntryPurpose Purpose { get; private set; }
    public StockEntryStatus Status { get; private set; }
    public DateOnly PostingDate { get; private set; }

    public Guid? SourceWarehouseId { get; private set; }
    public Guid? TargetWarehouseId { get; private set; }
    public Guid? SupplierId { get; private set; }
    public Guid? FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? KitchenId { get; private set; }
    public Guid? KitchenRequestId { get; private set; }
    public Guid? PurchaseOrderId { get; private set; }
    public Guid? ContributionKindId { get; private set; }

    /// <summary>A family return's issue (D3), or the transfer an automatic Loss belongs to (P9).</summary>
    public Guid? SourceEntryId { get; private set; }

    /// <summary>A link to a document outside Inventory, e.g. <c>KitchenReturn</c> + Kitchen's return id and number.</summary>
    /// <summary>INV2: the external reference type of a kitchen return (Kitchen's material return).</summary>
    public const string KitchenMaterialReturnRef = "KitchenMaterialReturn";

    public string? ExternalRefType { get; private set; }
    public Guid? ExternalRefId { get; private set; }
    public string? ExternalRefNumber { get; private set; }

    public Guid? AmendedFromId { get; private set; }

    /// <summary>DS-A: an Issue/Family's stock source filter (Any / Supplier / Association) - FEFO runs only among the
    /// batches the source allows.</summary>
    public DistributionSource? StockSource { get; private set; }
    public Guid? StockSourceSupplierId { get; private set; }

    public string? Reason { get; private set; }
    public string? ReferenceNumber { get; private set; }
    public string? Notes { get; private set; }
    public Guid? SeasonId { get; private set; }

    /// <summary>Null only for a system-created entry (the kitchen-return inbox handler) or a migrated old document that
    /// recorded no creator (old kitchen return receipts, Draft transfers) - review D-F1; never invented.</summary>
    public Guid? CreatedByEmployeeId { get; private set; }
    public Guid? SubmittedByEmployeeId { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public DateOnly? ReceivedOn { get; private set; }
    public Guid? ReceivedByEmployeeId { get; private set; }
    public Guid? CancelledByEmployeeId { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }

    public bool IsReceipt => EntryType == StockEntryType.Receipt;
    public bool IsIssue => EntryType == StockEntryType.Issue;
    public bool IsTransfer => EntryType == StockEntryType.Transfer;

    /// <summary>The warehouse whose stock this entry takes from (Issue, Transfer) - null for a Receipt.</summary>
    public Guid? MovedFromWarehouseId => SourceWarehouseId;

    public static Result<StockEntry> Create(string number, StockEntryHeader header, Guid createdByEmployeeId)
    {
        if (DomainErrors.Blank(number) || number.Length > NumberMaxLength)
        {
            return DomainErrors.NumberRequired;
        }

        if (createdByEmployeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return CreateCore(number, header, createdByEmployeeId);
    }

    /// <summary>Review D-F1: a system-created entry (the kitchen-return inbox handler) has no employee behind it.</summary>
    public static Result<StockEntry> CreateBySystem(string number, StockEntryHeader header) => CreateCore(number, header, null);

    private static Result<StockEntry> CreateCore(string number, StockEntryHeader header, Guid? createdByEmployeeId)
    {
        if (DomainErrors.Blank(number) || number.Length > NumberMaxLength)
        {
            return DomainErrors.NumberRequired;
        }

        Result valid = ValidateHeader(header);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        StockEntry entry = new(number, header.EntryType, header.Purpose, createdByEmployeeId);
        entry.Apply(header);
        return entry;
    }

    /// <summary>Plan §2.2 - the Type × Purpose matrix, the warehouses and the required party.</summary>
    public static Result ValidateHeader(StockEntryHeader h)
    {
        if (!PurposeFits(h.EntryType, h.Purpose))
        {
            return StockEntryErrors.PurposeMismatch;
        }

        switch (h.EntryType)
        {
            case StockEntryType.Receipt:
                if (h.TargetWarehouseId is null || h.TargetWarehouseId == Guid.Empty)
                {
                    return StockEntryErrors.TargetWarehouseRequired;
                }

                if (h.SourceWarehouseId is not null)
                {
                    return StockEntryErrors.SourceWarehouseNotAllowed;
                }

                break;
            case StockEntryType.Issue:
                if (h.SourceWarehouseId is null || h.SourceWarehouseId == Guid.Empty)
                {
                    return StockEntryErrors.SourceWarehouseRequired;
                }

                if (h.TargetWarehouseId is not null)
                {
                    return StockEntryErrors.TargetWarehouseNotAllowed;
                }

                break;
            default:
                if (h.SourceWarehouseId is null || h.SourceWarehouseId == Guid.Empty)
                {
                    return StockEntryErrors.SourceWarehouseRequired;
                }

                if (h.TargetWarehouseId is null || h.TargetWarehouseId == Guid.Empty)
                {
                    return StockEntryErrors.TargetWarehouseRequired;
                }

                if (h.SourceWarehouseId == h.TargetWarehouseId)
                {
                    return StockEntryErrors.SameWarehouse;
                }

                break;
        }

        // INV2 review F1: DS-A's invariant (Distribution.EnsureSourceInvariant) - a stock source belongs to Issue/Family
        // only, and a source supplier is set exactly when the source is Supplier.
        if (h.StockSource is not null && h.Purpose != StockEntryPurpose.Family)
        {
            return StockEntryErrors.StockSourceNotAllowed;
        }

        if (h.StockSource == DistributionSource.Supplier != h.StockSourceSupplierId is not null)
        {
            return StockEntryErrors.StockSourceSupplierMismatch;
        }

        // INV2 review F2: the optional links belong to some purposes only (§2.2). A purchase order may link a Donation too
        // (P4: an old donor receipt could be raised against a PO; S5 migrates it as a Donation).
        if (h.PurchaseOrderId is not null && h.Purpose is not (StockEntryPurpose.Purchase or StockEntryPurpose.Donation))
        {
            return StockEntryErrors.LinkNotAllowed;
        }

        if (h.KitchenRequestId is not null && h.Purpose != StockEntryPurpose.Kitchen)
        {
            return StockEntryErrors.LinkNotAllowed;
        }

        if (h.SourceEntryId is not null && h.Purpose is not (StockEntryPurpose.FamilyReturn or StockEntryPurpose.Loss))
        {
            return StockEntryErrors.LinkNotAllowed;
        }

        // RVF: a party the purpose does not use is refused - a stray family or person id was counted as a real link (the person
        // usage probe, the list's family filter, the party column).
        bool familyPurpose = h.Purpose is StockEntryPurpose.Family or StockEntryPurpose.FamilyReturn;
        bool kitchenPurpose = h.Purpose is StockEntryPurpose.Kitchen or StockEntryPurpose.KitchenReturn;
        bool supplierPurpose = h.Purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase or StockEntryPurpose.SupplierReturn;
        if (!familyPurpose && (h.FamilyId is not null || h.BeneficiaryId is not null)
            || !kitchenPurpose && h.KitchenId is not null
            || !supplierPurpose && h.SupplierId is not null)
        {
            return StockEntryErrors.PartyNotAllowed;
        }

        return h.Purpose switch
        {
            StockEntryPurpose.Purchase or StockEntryPurpose.SupplierReturn when h.SupplierId is null => StockEntryErrors.SupplierRequired,
            StockEntryPurpose.FamilyReturn or StockEntryPurpose.Family when h.FamilyId is null => StockEntryErrors.FamilyRequired,
            StockEntryPurpose.KitchenReturn or StockEntryPurpose.Kitchen when h.KitchenId is null => StockEntryErrors.KitchenRequired,
            // INV2-S5 review R-2 (P4): a return needed a reason (old CreateReturnValidator), as a write-off does.
            StockEntryPurpose.InternalUse or StockEntryPurpose.Loss or StockEntryPurpose.FamilyReturn or StockEntryPurpose.SupplierReturn
                when DomainErrors.Blank(h.Reason) => StockEntryErrors.ReasonRequired,
            _ when h.Reason is { Length: > ReasonMaxLength } => DomainErrors.ValueOutOfRange,
            _ => Result.Success(),
        };
    }

    public static bool PurposeFits(StockEntryType type, StockEntryPurpose purpose) => type switch
    {
        StockEntryType.Receipt => purpose is StockEntryPurpose.Donation or StockEntryPurpose.Purchase
            or StockEntryPurpose.FamilyReturn or StockEntryPurpose.KitchenReturn,
        StockEntryType.Issue => purpose is StockEntryPurpose.Family or StockEntryPurpose.Kitchen
            or StockEntryPurpose.SupplierReturn or StockEntryPurpose.InternalUse or StockEntryPurpose.Loss,
        StockEntryType.Transfer => purpose == StockEntryPurpose.Transfer,
        _ => false,
    };

    /// <summary>Draft only: replaces the whole header. The type and purpose may change with it (the form's type cards).</summary>
    public Result ReplaceHeader(StockEntryHeader header)
    {
        if (Status != StockEntryStatus.Draft)
        {
            return StockEntryErrors.NotDraft;
        }

        Result valid = ValidateHeader(header);
        if (valid.IsFailure)
        {
            return valid;
        }

        EntryType = header.EntryType;
        Purpose = header.Purpose;
        Apply(header);
        Touch();
        return Result.Success();
    }

    private void Apply(StockEntryHeader h)
    {
        PostingDate = h.PostingDate;
        SourceWarehouseId = h.SourceWarehouseId;
        TargetWarehouseId = h.TargetWarehouseId;
        SupplierId = h.SupplierId;
        FamilyId = h.FamilyId;
        BeneficiaryId = h.BeneficiaryId;
        KitchenId = h.KitchenId;
        KitchenRequestId = h.KitchenRequestId;
        PurchaseOrderId = h.PurchaseOrderId;
        ContributionKindId = h.ContributionKindId;
        SourceEntryId = h.SourceEntryId;
        StockSource = h.StockSource;
        StockSourceSupplierId = h.StockSourceSupplierId;
        Reason = string.IsNullOrWhiteSpace(h.Reason) ? null : h.Reason.Trim();
        ReferenceNumber = h.ReferenceNumber;
        Notes = h.Notes;
    }

    /// <summary>System links set by the integration handlers / the transit-loss path (not user-editable).</summary>
    public void LinkExternal(string type, Guid id, string? number)
    {
        ExternalRefType = type;
        ExternalRefId = id;
        ExternalRefNumber = number;
    }

    public void StampSeason(Guid? seasonId) => SeasonId = seasonId;

    public void MarkLinesChanged() => Touch();

    public Result Submit(Guid employeeId, DateTime nowUtc)
    {
        if (Status != StockEntryStatus.Draft)
        {
            return StockEntryErrors.NotDraft;
        }

        // INV2 review F4: a kitchen return moves only by receive (§2.3).
        if (Purpose == StockEntryPurpose.KitchenReturn)
        {
            return StockEntryErrors.ReceiveOnly;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = StockEntryStatus.Submitted;
        SubmittedByEmployeeId = employeeId;
        SubmittedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>D2: a transfer whose target needs receiving leaves the source and waits.</summary>
    public Result MarkInTransit(Guid employeeId, DateTime nowUtc)
    {
        if (!IsTransfer)
        {
            return StockEntryErrors.PurposeMismatch;
        }

        if (Status != StockEntryStatus.Draft)
        {
            return StockEntryErrors.NotDraft;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        Status = StockEntryStatus.InTransit;
        SubmittedByEmployeeId = employeeId;
        SubmittedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>InTransit transfer, or a system-created Draft kitchen return → Submitted. <paramref name="reason"/> is
    /// the shortfall reason (stored as <see cref="Reason"/>).</summary>
    public Result Receive(Guid employeeId, DateOnly receivedOn, DateTime nowUtc, string? reason)
    {
        bool waiting = Status == StockEntryStatus.InTransit
            || Status == StockEntryStatus.Draft && Purpose == StockEntryPurpose.KitchenReturn;
        if (!waiting)
        {
            return StockEntryErrors.NotReceivable;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (reason is { Length: > ReasonMaxLength })
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (Status == StockEntryStatus.Draft)
        {
            SubmittedByEmployeeId = employeeId;
            SubmittedAtUtc = nowUtc;
        }

        Status = StockEntryStatus.Submitted;
        ReceivedOn = receivedOn;
        ReceivedByEmployeeId = employeeId;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            Reason = reason.Trim();
        }

        return Result.Success();
    }

    public Result Cancel(Guid employeeId, string reason, DateTime nowUtc)
    {
        if (Status is not (StockEntryStatus.Submitted or StockEntryStatus.InTransit))
        {
            return StockEntryErrors.NotCancellable;
        }

        if (DomainErrors.Blank(reason))
        {
            return StockEntryErrors.CancelReasonRequired;
        }

        if (employeeId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (reason.Trim().Length > ReasonMaxLength)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Status = StockEntryStatus.Cancelled;
        CancelledByEmployeeId = employeeId;
        CancelledAtUtc = nowUtc;
        CancelReason = reason.Trim();
        return Result.Success();
    }

    /// <summary>Plan §2.3: only a Draft may be soft-deleted (BR-007).</summary>
    public Result Delete()
    {
        if (Status != StockEntryStatus.Draft)
        {
            return StockEntryErrors.NotDraft;
        }

        // INV2 review F4: a system kitchen return stands for goods on their way back; it is received, never discarded.
        if (Purpose == StockEntryPurpose.KitchenReturn)
        {
            return StockEntryErrors.ReceiveOnly;
        }

        SetActive(false);
        return Result.Success();
    }

    /// <summary>Cancelled only → a new Draft with the same header, linked by <see cref="AmendedFromId"/>.</summary>
    public Result<StockEntry> CreateAmendment(string number, Guid employeeId)
    {
        if (Status != StockEntryStatus.Cancelled)
        {
            return StockEntryErrors.AmendOnlyCancelled;
        }

        Result<StockEntry> created = Create(number, Header(), employeeId);
        if (created.IsFailure)
        {
            return created;
        }

        StockEntry amendment = created.Value!;
        amendment.AmendedFromId = Id;
        amendment.ExternalRefType = ExternalRefType;
        amendment.ExternalRefId = ExternalRefId;
        amendment.ExternalRefNumber = ExternalRefNumber;
        return amendment;
    }

    public StockEntryHeader Header() => new(
        EntryType, Purpose, PostingDate, SourceWarehouseId, TargetWarehouseId, SupplierId, FamilyId, BeneficiaryId, KitchenId,
        KitchenRequestId, PurchaseOrderId, ContributionKindId, SourceEntryId, StockSource, StockSourceSupplierId, Reason,
        ReferenceNumber, Notes);
}

/// <summary>The editable header of a <see cref="StockEntry"/> (create and replace).</summary>
internal sealed record StockEntryHeader(
    StockEntryType EntryType,
    StockEntryPurpose Purpose,
    DateOnly PostingDate,
    Guid? SourceWarehouseId,
    Guid? TargetWarehouseId,
    Guid? SupplierId,
    Guid? FamilyId,
    Guid? BeneficiaryId,
    Guid? KitchenId,
    Guid? KitchenRequestId,
    Guid? PurchaseOrderId,
    Guid? ContributionKindId,
    Guid? SourceEntryId,
    DistributionSource? StockSource,
    Guid? StockSourceSupplierId,
    string? Reason,
    string? ReferenceNumber,
    string? Notes);
