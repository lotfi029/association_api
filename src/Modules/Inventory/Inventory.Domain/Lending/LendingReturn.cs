using Inventory.Domain.Errors;
using SharedKernel;

namespace Inventory.Domain.Lending;

/// <summary>LR (plan §4.2) «استلام مرتجع إعارة», <c>LRT_000001</c>. A return is confirmed when it is recorded (no Draft):
/// every line closes its lending line in the same transaction. <see cref="WarehouseId"/> may differ from the issuing
/// warehouse (main, in the caller's write scope).</summary>
internal sealed class LendingReturn : Entity, IAuditable
{
    public const int NameMax = 150;

    private LendingReturn()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid LendingId { get; private set; }
    public DateOnly ReturnedOn { get; private set; }
    public Guid ReceivedByEmployeeId { get; private set; }
    public string ReturnedByName { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public string? Notes { get; private set; }

    public static Result<LendingReturn> Create(
        string number, Guid lendingId, DateOnly returnedOn, Guid receivedByEmployeeId, string returnedByName, Guid warehouseId, string? notes)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (lendingId == Guid.Empty || receivedByEmployeeId == Guid.Empty || warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(returnedByName))
        {
            return DomainErrors.NameRequired;
        }

        return new LendingReturn
        {
            Number = number,
            LendingId = lendingId,
            ReturnedOn = returnedOn,
            ReceivedByEmployeeId = receivedByEmployeeId,
            ReturnedByName = returnedByName.Trim(),
            WarehouseId = warehouseId,
            Notes = notes,
        };
    }
}

internal sealed class LendingReturnItem : Entity
{
    private LendingReturnItem()
    {
    }

    public Guid ReturnId { get; private set; }
    public Guid LendingItemId { get; private set; }
    public UnitCondition ConditionIn { get; private set; }
    public ReturnLineOutcome Outcome { get; private set; }
    public string? NotesIn { get; private set; }

    public static Result<LendingReturnItem> Create(Guid returnId, Guid lendingItemId, UnitCondition conditionIn, ReturnLineOutcome outcome, string? notesIn)
    {
        if (returnId == Guid.Empty || lendingItemId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(conditionIn) || !Enum.IsDefined(outcome))
        {
            return DomainErrors.ValueInvalid;
        }

        return new LendingReturnItem { ReturnId = returnId, LendingItemId = lendingItemId, ConditionIn = conditionIn, Outcome = outcome, NotesIn = notesIn };
    }
}

/// <summary>LR (plan §4.2, D3/D13) «طلب تكهين», <c>RTR_000001</c>: unit lines and/or product+batch+quantity lines, one
/// approval (approver ≠ requester). <see cref="SourceReturnId"/> = the lending return that created it (D14).</summary>
internal sealed class RetirementRequest : Entity, IAuditable
{
    public const int TextMax = 1000;

    private RetirementRequest()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid WarehouseId { get; private set; }
    public RetirementReason Reason { get; private set; }
    public string? Details { get; private set; }
    public DisposalMethod? DisposalMethod { get; private set; }
    public RetirementStatus Status { get; private set; }
    public Guid RequestedByEmployeeId { get; private set; }
    public DateTime RequestedAtUtc { get; private set; }
    public Guid? DecidedByEmployeeId { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }
    public Guid? SourceReturnId { get; private set; }

    public static bool DetailsRequired(RetirementReason reason) => reason is RetirementReason.Other or RetirementReason.Lost;

    public static Result<RetirementRequest> Create(
        string number, Guid warehouseId, RetirementReason reason, string? details, DisposalMethod? disposal,
        Guid requestedBy, DateTime atUtc, Guid? sourceReturnId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (warehouseId == Guid.Empty || requestedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(reason) || disposal is { } d && !Enum.IsDefined(d))
        {
            return DomainErrors.ValueInvalid;
        }

        if (DetailsRequired(reason) && DomainErrors.Blank(details))
        {
            return RetirementErrors.DetailsRequired;
        }

        return new RetirementRequest
        {
            Number = number,
            WarehouseId = warehouseId,
            Reason = reason,
            Details = string.IsNullOrWhiteSpace(details) ? null : details.Trim(),
            DisposalMethod = disposal,
            Status = RetirementStatus.Pending,
            RequestedByEmployeeId = requestedBy,
            RequestedAtUtc = atUtc,
            SourceReturnId = sourceReturnId,
        };
    }

    public Result Approve(Guid by, string? note, DisposalMethod? disposal, DateTime atUtc)
    {
        if (Status != RetirementStatus.Pending)
        {
            return RetirementErrors.NotPending;
        }

        if (by == RequestedByEmployeeId)
        {
            return RetirementErrors.SelfApproval;
        }

        Status = RetirementStatus.Approved;
        DecidedByEmployeeId = by;
        DecidedAtUtc = atUtc;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        DisposalMethod = disposal ?? DisposalMethod;
        Touch();
        return Result.Success();
    }

    public Result Reject(Guid by, string note, DateTime atUtc)
    {
        if (Status != RetirementStatus.Pending)
        {
            return RetirementErrors.NotPending;
        }

        if (by == RequestedByEmployeeId)
        {
            return RetirementErrors.SelfApproval;
        }

        if (DomainErrors.Blank(note))
        {
            return RetirementErrors.DecisionNoteRequired;
        }

        Status = RetirementStatus.Rejected;
        DecidedByEmployeeId = by;
        DecidedAtUtc = atUtc;
        DecisionNote = note.Trim();
        Touch();
        return Result.Success();
    }

    public Result Cancel(Guid by)
    {
        if (Status != RetirementStatus.Pending)
        {
            return RetirementErrors.NotPending;
        }

        if (by != RequestedByEmployeeId)
        {
            return RetirementErrors.OnlyRequesterCancels;
        }

        Status = RetirementStatus.Cancelled;
        Touch();
        return Result.Success();
    }
}

/// <summary>A unit line (<see cref="UnitId"/>) XOR a quantity line (<see cref="ProductId"/> + <see cref="BatchId"/> +
/// <see cref="Quantity"/>) - the ERD CHECK. <see cref="PreviousUnitStatus"/> restores the unit on reject.</summary>
internal sealed class RetirementRequestItem : Entity
{
    private RetirementRequestItem()
    {
    }

    public Guid RequestId { get; private set; }
    public Guid? UnitId { get; private set; }
    public Guid? ProductId { get; private set; }
    public Guid? BatchId { get; private set; }
    public decimal? Quantity { get; private set; }
    public LendableUnitStatus? PreviousUnitStatus { get; private set; }

    /// <summary>The unit's warehouse when requested (null for a lost unit) - restores it on reject.</summary>
    public Guid? PreviousWarehouseId { get; private set; }

    public decimal? UnitValueSnapshot { get; private set; }

    public static Result<RetirementRequestItem> ForUnit(Guid requestId, Guid unitId, LendableUnitStatus previous, Guid? previousWarehouseId, decimal? value)
    {
        if (requestId == Guid.Empty || unitId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new RetirementRequestItem
        {
            RequestId = requestId,
            UnitId = unitId,
            PreviousUnitStatus = previous,
            PreviousWarehouseId = previousWarehouseId,
            UnitValueSnapshot = value,
        };
    }

    public static Result<RetirementRequestItem> ForQuantity(Guid requestId, Guid productId, Guid batchId, decimal quantity, decimal? value)
    {
        if (requestId == Guid.Empty || productId == Guid.Empty || batchId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new RetirementRequestItem { RequestId = requestId, ProductId = productId, BatchId = batchId, Quantity = quantity, UnitValueSnapshot = value };
    }
}

/// <summary>D-L7: the signed pledge «إقرار», return photos, committee minutes. The <c>DistributionProofFile</c> shape:
/// metadata only, the file through <c>IFileStorage</c>, removal is a soft flag (BR-007).</summary>
internal sealed class LendingAttachment : Entity, IAuditable
{
    private LendingAttachment()
    {
    }

    public LendingAttachmentOwner OwnerType { get; private set; }
    public Guid OwnerId { get; private set; }
    public LendingAttachmentKind Kind { get; private set; }
    public string OriginalName { get; private set; } = null!;
    public string RelativePath { get; private set; } = null!;
    public string ContentType { get; private set; } = null!;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = null!;
    public Guid UploadedByEmployeeId { get; private set; }

    public static Result<LendingAttachment> Create(
        LendingAttachmentOwner ownerType, Guid ownerId, LendingAttachmentKind kind, string originalName, string relativePath,
        string contentType, long sizeBytes, string sha256, Guid uploadedBy)
    {
        if (ownerId == Guid.Empty || uploadedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (DomainErrors.Blank(originalName))
        {
            return DomainErrors.NameRequired;
        }

        if (DomainErrors.Blank(relativePath) || DomainErrors.Blank(contentType) || DomainErrors.Blank(sha256))
        {
            return DomainErrors.ValueRequired;
        }

        return new LendingAttachment
        {
            OwnerType = ownerType,
            OwnerId = ownerId,
            Kind = kind,
            OriginalName = originalName,
            RelativePath = relativePath,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Sha256 = sha256,
            UploadedByEmployeeId = uploadedBy,
        };
    }

    public void MarkRemoved() => SetActive(false);
}
