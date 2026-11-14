using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Distributions;

/// <summary>
/// KV2 (BRD §14): <c>KMD_</c>. Modes Beneficiaries (named active family members), Destination (K6, with a text copy of its
/// name), Bulk (free text); methods Direct / Transfer. Draft → Approved → Dispatched (batches allocated FEFO, deducted all or
/// nothing) → Delivered (receiver name, optional proof, a shortfall needs a reason), or Cancelled (after dispatch the servings
/// go back to their batches, or to waste when the batch has expired - R10).
/// </summary>
internal sealed class MealDistribution : Entity, IAuditable, IKitchenScoped
{
    private MealDistribution()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid SeasonId { get; private set; }
    public MealDistributionMode Mode { get; private set; }
    public MealDistributionMethod Method { get; private set; }
    public Guid? DestinationId { get; private set; }
    public string? DestinationNameCopy { get; private set; }
    public string? RecipientNote { get; private set; }
    public DateOnly PlannedDate { get; private set; }
    public DateOnly? ActualDate { get; private set; }
    public MealDistributionStatus Status { get; private set; }
    public string? ReceiverName { get; private set; }
    public Guid? ProofFileId { get; private set; }
    public string? ProofFileName { get; private set; }
    public string? ShortfallReason { get; private set; }
    public string? CancelReason { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime? DispatchedAtUtc { get; private set; }

    public static Result<MealDistribution> Create(
        string number, Guid kitchenId, Guid seasonId, MealDistributionMode mode, MealDistributionMethod method, Guid? destinationId,
        string? destinationName, string? recipientNote, DateOnly plannedDate, Guid? employeeId)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (kitchenId == Guid.Empty || seasonId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(mode) || !Enum.IsDefined(method))
        {
            return DomainErrors.ValueInvalid;
        }

        if (mode == MealDistributionMode.Destination && destinationId is null)
        {
            return MealDistributionErrors.DestinationRequired;
        }

        if (mode == MealDistributionMode.Bulk && DomainErrors.Blank(recipientNote))
        {
            return MealDistributionErrors.RecipientNoteRequired;
        }

        return new MealDistribution
        {
            Number = number,
            KitchenId = kitchenId,
            SeasonId = seasonId,
            Mode = mode,
            Method = method,
            DestinationId = mode == MealDistributionMode.Destination ? destinationId : null,
            DestinationNameCopy = mode == MealDistributionMode.Destination ? destinationName : null,
            RecipientNote = string.IsNullOrWhiteSpace(recipientNote) ? null : recipientNote.Trim(),
            PlannedDate = plannedDate,
            Status = MealDistributionStatus.Draft,
            EmployeeId = employeeId,
        };
    }

    public Result UpdateDraft(DateOnly plannedDate, string? recipientNote, MealDistributionMethod method)
    {
        if (Status != MealDistributionStatus.Draft)
        {
            return MealDistributionErrors.NotDraft;
        }

        PlannedDate = plannedDate;
        Method = method;
        RecipientNote = string.IsNullOrWhiteSpace(recipientNote) ? null : recipientNote.Trim();
        return Result.Success();
    }

    public Result Approve()
    {
        if (Status != MealDistributionStatus.Draft)
        {
            return MealDistributionErrors.NotDraft;
        }

        Status = MealDistributionStatus.Approved;
        return Result.Success();
    }

    public Result Dispatch(DateTime nowUtc)
    {
        if (Status != MealDistributionStatus.Approved)
        {
            return MealDistributionErrors.InvalidTransition;
        }

        Status = MealDistributionStatus.Dispatched;
        DispatchedAtUtc = nowUtc;
        return Result.Success();
    }

    public Result Deliver(DateOnly actualDate, string? receiverName, string? shortfallReason)
    {
        if (Status != MealDistributionStatus.Dispatched)
        {
            return MealDistributionErrors.InvalidTransition;
        }

        ActualDate = actualDate;
        ReceiverName = string.IsNullOrWhiteSpace(receiverName) ? null : receiverName.Trim();
        ShortfallReason = string.IsNullOrWhiteSpace(shortfallReason) ? null : shortfallReason.Trim();
        Status = MealDistributionStatus.Delivered;
        return Result.Success();
    }

    public void SetProof(Guid? fileId, string? fileName)
    {
        ProofFileId = fileId;
        ProofFileName = fileName;
    }

    public Result Cancel(string? reason)
    {
        if (Status is MealDistributionStatus.Delivered or MealDistributionStatus.Cancelled)
        {
            return MealDistributionErrors.InvalidTransition;
        }

        if (Status == MealDistributionStatus.Dispatched && DomainErrors.Blank(reason))
        {
            return MealDistributionErrors.CancelReasonRequired;
        }

        CancelReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        Status = MealDistributionStatus.Cancelled;
        return Result.Success();
    }

    public void MarkLinesChanged() => Touch();
}

/// <summary>KV2 (BRD MD-6): a meal with requested, dispatched and delivered quantities; Beneficiaries mode names the family.</summary>
internal sealed class MealDistributionLine : Entity
{
    private MealDistributionLine()
    {
    }

    public Guid DistributionId { get; private set; }
    public Guid MealId { get; private set; }
    public Guid? FamilyId { get; private set; }
    public int RequestedQty { get; private set; }
    public int DispatchedQty { get; private set; }
    public int? DeliveredQty { get; private set; }
    public Guid? OverrideBatchId { get; private set; }

    public static Result<MealDistributionLine> Create(Guid distributionId, Guid mealId, Guid? familyId, int requestedQty, Guid? overrideBatchId)
    {
        if (distributionId == Guid.Empty || mealId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return requestedQty <= 0
            ? MealDistributionErrors.QuantityMustBePositive
            : new MealDistributionLine { DistributionId = distributionId, MealId = mealId, FamilyId = familyId, RequestedQty = requestedQty, OverrideBatchId = overrideBatchId };
    }

    public void SetDispatched(int qty) => DispatchedQty = qty;

    public Result SetDelivered(int qty)
    {
        if (qty < 0 || qty > DispatchedQty)
        {
            return DomainErrors.ValueOutOfRange;
        }

        DeliveredQty = qty;
        return Result.Success();
    }
}

/// <summary>KV2: which batch served which line, and how many (MB-5, FEFO at dispatch).</summary>
internal sealed class MealDistributionAllocation
{
    private MealDistributionAllocation()
    {
    }

    public Guid Id { get; private set; }
    public Guid DistributionId { get; private set; }
    public Guid LineId { get; private set; }
    public Guid MealBatchId { get; private set; }
    public int Qty { get; private set; }

    public static Result<MealDistributionAllocation> Create(Guid distributionId, Guid lineId, Guid mealBatchId, int qty) =>
        lineId == Guid.Empty || mealBatchId == Guid.Empty
            ? DomainErrors.IdRequired
            : qty <= 0
                ? DomainErrors.ValueOutOfRange
                : new MealDistributionAllocation { Id = Guid.CreateVersion7(), DistributionId = distributionId, LineId = lineId, MealBatchId = mealBatchId, Qty = qty };
}
