using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using SharedKernel;

namespace Kitchen.Domain.Production;

/// <summary>
/// KX (FR-017, plan §2.1): an extra material asked for one open production order - a material outside its meal's
/// recipe, or more of one in it. The order is the meal (FR-017.2a): <see cref="MealId"/> is a copy of the order's.
/// <para>The split (<see cref="FromKitchenQty"/> / <see cref="FromStoreQty"/> / <see cref="ToPurchaseQty"/>) and the
/// value are computed by the handler at create and again at approval (X-D5); what this entity holds is the last
/// computed figure. Once Approved, the extra owns one <see cref="ProductionOrderLine"/> (<c>IsExtra</c>), its Extra-purpose
/// requests (found by their <c>SourceExtraId</c> - store side and purchase side, KXF-1) and at most one purchase order
/// (<see cref="PurchaseOrderId"/>, pre-assigned).</para>
/// <para>Every status change - and every quantity change after approval (reduce, closed short), as a same-status row -
/// raises <see cref="ProductionExtraStatusChanged"/>; one handler writes <see cref="ProductionExtraStatusHistory"/>.
/// An auto-approval is a SYSTEM row (no employee, note «ضمن صلاحية مدير المطبخ (≤ الحد)»), so every human approval
/// keeps approver ≠ requester (review note on auto-approval).</para>
/// </summary>
internal sealed class ProductionExtra : Entity, IAuditable, ISeasonStamped
{
    public const int ReasonTextMin = 3;
    public const int ReasonTextMax = 500;
    public const string WithinLimitNote = "ضمن صلاحية مدير المطبخ (≤ الحد)";

    /// <summary>KXF-6 (P5): the create row's note, stored in Arabic. Rows written before KXF-6 hold the key
    /// <c>"created"</c>; the extras history read maps them through <c>KitchenSystemNotes.ExtraNote</c>.</summary>
    public const string CreatedNote = "أُنشئ الطلب";

    private ProductionExtra()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid KitchenId { get; private set; }
    public Guid? SeasonId { get; private set; }

    public void StampSeason(Guid seasonId) => SeasonId = seasonId;

    /// <summary>The order's plan; null for a manual order.</summary>
    public Guid? PlanId { get; private set; }

    public Guid ProductionOrderId { get; private set; }
    public Guid MealId { get; private set; }

    /// <summary>A bare Guid into <c>inv.Products</c>.</summary>
    public Guid ProductId { get; private set; }

    public ExtraKind Kind { get; private set; }
    public decimal Quantity { get; private set; }
    public ExtraReason ReasonCategory { get; private set; }
    public string ReasonText { get; private set; } = null!;
    public ExtraCharge Charge { get; private set; }

    public decimal FromKitchenQty { get; private set; }
    public decimal FromStoreQty { get; private set; }
    public decimal ToPurchaseQty { get; private set; }
    public decimal? EstimatedUnitValue { get; private set; }
    public decimal? EstimatedValue { get; private set; }
    public bool ApprovalRequired { get; private set; }

    public ExtraStatus Status { get; private set; }
    public Guid RequestedByEmployeeId { get; private set; }
    public DateTime RequestedAtUtc { get; private set; }

    /// <summary>Null on an auto-approval (the system decided, X-D2).</summary>
    public Guid? DecidedByEmployeeId { get; private set; }

    public DateTime? DecidedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }

    /// <summary>KXF-1 (H1): the store request raised AT APPROVAL - written once, shown on the detail, never read for logic.
    /// The extra's requests are found by <c>MaterialRequest.SourceExtraId</c> (<c>ExtraRequests.OutstandingAsync</c>);
    /// neither a re-request nor the purchase receipt moves this pointer.</summary>
    public Guid? MaterialRequestId { get; private set; }

    /// <summary>The pre-assigned purchase order (a bare Guid into <c>inv.PurchaseOrders</c>); cleared when it is
    /// cancelled (<see cref="SourceStatus"/> then says so).</summary>
    public Guid? PurchaseOrderId { get; private set; }

    /// <summary>The order line created at approval; null before, and after the line was deleted (C9).</summary>
    public Guid? ProductionOrderLineId { get; private set; }

    public ExtraSourceStatus? SourceStatus { get; private set; }

    /// <summary>KXF-5 (W1): when the kitchen dealt with a <see cref="ExtraSourceStatus.PurchaseCancelled"/> by reducing the
    /// extra - set by <see cref="Reduce"/>, cleared by a new purchase cancellation. <see cref="SourceStatus"/> keeps saying
    /// what happened (history); this says it needs nothing more. Null = not resolved (or nothing to resolve).</summary>
    public DateTime? SourceResolvedAtUtc { get; private set; }

    public bool IsOpen => Status is ExtraStatus.PendingApproval or ExtraStatus.Approved;

    public bool ChargeToOverhead => Charge == ExtraCharge.KitchenOverhead;

    public static Result<ProductionExtra> Create(
        string number, Guid kitchenId, Guid? planId, Guid productionOrderId, Guid mealId, Guid productId, ExtraKind kind,
        decimal quantity, ExtraReason reasonCategory, string reasonText, ExtraCharge charge, Guid requestedBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (DomainErrors.Blank(reasonText))
        {
            return DomainErrors.ValueRequired;
        }

        if (kitchenId == Guid.Empty || productionOrderId == Guid.Empty || mealId == Guid.Empty || productId == Guid.Empty
            || requestedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (!Enum.IsDefined(kind) || !Enum.IsDefined(reasonCategory) || !Enum.IsDefined(charge))
        {
            return DomainErrors.ValueOutOfRange;
        }

        var extra = new ProductionExtra
        {
            Number = number,
            KitchenId = kitchenId,
            PlanId = planId,
            ProductionOrderId = productionOrderId,
            MealId = mealId,
            ProductId = productId,
            Kind = kind,
            Quantity = quantity,
            ReasonCategory = reasonCategory,
            ReasonText = reasonText.Trim(),
            Charge = charge,
            Status = ExtraStatus.PendingApproval,
            RequestedByEmployeeId = requestedBy,
            RequestedAtUtc = nowUtc,
        };
        extra.AddDomainEvent(new ProductionExtraStatusChanged(extra.Id, null, ExtraStatus.PendingApproval, BySystem: false, CreatedNote));
        return extra;
    }

    /// <summary>The split and value the handler just computed (X-D5); frozen on the row until the next computation.</summary>
    public Result SetSplit(decimal fromKitchen, decimal fromStore, decimal toPurchase, decimal? unitValue, decimal? value, bool approvalRequired)
    {
        if (fromKitchen < 0 || fromStore < 0 || toPurchase < 0 || fromKitchen + fromStore + toPurchase != Quantity)
        {
            return DomainErrors.ValueOutOfRange;
        }

        FromKitchenQty = fromKitchen;
        FromStoreQty = fromStore;
        ToPurchaseQty = toPurchase;
        EstimatedUnitValue = unitValue;
        EstimatedValue = value;
        ApprovalRequired = approvalRequired;

        return Result.Success();
    }

    /// <summary>X-D2: within the kitchen manager's limit - approved by the system on submit (a system history row).</summary>
    public Result ApproveWithinLimit(DateTime nowUtc)
    {
        if (Status != ExtraStatus.PendingApproval)
        {
            return Result.Failure(ExtraErrors.NotPending);
        }

        DecidedAtUtc = nowUtc;
        ChangeStatus(ExtraStatus.Approved, bySystem: true, WithinLimitNote);
        return Result.Success();
    }

    /// <summary>X-D4: a human approval; the approver must not be the requester (SoD).</summary>
    public Result Approve(Guid approverId, DateTime nowUtc, string? note)
    {
        if (Status != ExtraStatus.PendingApproval)
        {
            return Result.Failure(ExtraErrors.NotPending);
        }

        if (approverId == RequestedByEmployeeId)
        {
            return Result.Failure(ExtraErrors.SelfApproval);
        }

        DecidedByEmployeeId = approverId;
        DecidedAtUtc = nowUtc;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ChangeStatus(ExtraStatus.Approved, bySystem: false, DecisionNote);
        return Result.Success();
    }

    /// <summary>FR-017.13: a rejection needs a note; nothing was reserved, so nothing is released.</summary>
    public Result Reject(Guid approverId, DateTime nowUtc, string note)
    {
        if (Status != ExtraStatus.PendingApproval)
        {
            return Result.Failure(ExtraErrors.NotPending);
        }

        if (string.IsNullOrWhiteSpace(note))
        {
            return Result.Failure(ExtraErrors.RejectNoteRequired);
        }

        DecidedByEmployeeId = approverId;
        DecidedAtUtc = nowUtc;
        DecisionNote = note.Trim();
        ChangeStatus(ExtraStatus.Rejected, bySystem: false, DecisionNote);
        return Result.Success();
    }

    /// <summary>From PendingApproval or Approved - the caller checks C9 (nothing issued, received or consumed) and
    /// handles the line and the request first.</summary>
    public Result Cancel(string reason, bool bySystem)
    {
        if (!IsOpen)
        {
            return Result.Failure(ExtraErrors.NotOpen);
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        ChangeStatus(ExtraStatus.Cancelled, bySystem, reason.Trim());
        return Result.Success();
    }

    public void AttachLine(Guid lineId) => ProductionOrderLineId = lineId;

    public void AttachRequest(Guid requestId) => MaterialRequestId = requestId;

    public void AttachPurchaseOrder(Guid purchaseOrderId) => PurchaseOrderId = purchaseOrderId;

    /// <summary>C9: the order line was deleted (cancel, or reduced/closed short to nothing). The note carries its last
    /// quantities, so the deleted line stays traceable.</summary>
    public void DetachLine(string note)
    {
        ProductionOrderLineId = null;
        Note(note, bySystem: false);
    }

    /// <summary>C5: the extra's purchase order was cancelled (Inventory). The extra is NOT cancelled; the kitchen
    /// cancels or reduces it.</summary>
    public void MarkPurchaseCancelled(string note)
    {
        PurchaseOrderId = null;
        SourceStatus = ExtraSourceStatus.PurchaseCancelled;
        SourceResolvedAtUtc = null;
        Note(note, bySystem: true);
    }

    /// <summary>R3: the purchase order was closed short - only the received part comes; the extra shrinks by the
    /// missing part.</summary>
    public Result MarkClosedShort(decimal missing, decimal received, string note)
    {
        if (missing < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (received < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Quantity -= missing;
        ToPurchaseQty = received;
        SourceStatus = ExtraSourceStatus.ClosedShort;
        Note(note, bySystem: true);

        return Result.Success();
    }

    /// <summary>C7: the purchase arrived after the order was produced or cancelled - no request is created; the goods
    /// stay in the store.</summary>
    public void MarkReceivedAfterClose(string note)
    {
        SourceStatus = ExtraSourceStatus.ReceivedAfterClose;
        Note(note, bySystem: true);
    }

    /// <summary>C5/R2: the kitchen lowers an approved extra. The caller has checked the minimum (issued + kitchen
    /// part) and adjusted the line and the request. KXF-5 (W1): after a purchase cancellation nothing more can arrive (F6),
    /// so a reduce is the kitchen's answer to it - <see cref="SourceResolvedAtUtc"/> is set and a history row says so.</summary>
    public Result Reduce(decimal quantity, decimal fromKitchen, decimal fromStore, decimal toPurchase, string note, DateTime nowUtc)
    {
        if (quantity <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (fromKitchen + fromStore + toPurchase != quantity || fromKitchen < 0 || fromStore < 0 || toPurchase < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Quantity = quantity;
        FromKitchenQty = fromKitchen;
        FromStoreQty = fromStore;
        ToPurchaseQty = toPurchase;
        if (EstimatedUnitValue is { } unit)
        {
            EstimatedValue = Math.Round(unit * quantity, 2);
        }

        Note(note, bySystem: false);
        if (SourceStatus == ExtraSourceStatus.PurchaseCancelled && SourceResolvedAtUtc is null)
        {
            SourceResolvedAtUtc = nowUtc;
            Note("عولج إلغاء الشراء بالتخفيض", bySystem: false);
        }

        return Result.Success();
    }

    /// <summary>A same-status history row (a quantity or source change after approval).</summary>
    public void Note(string note, bool bySystem) =>
        AddDomainEvent(new ProductionExtraStatusChanged(Id, Status, Status, bySystem, note));

    private void ChangeStatus(ExtraStatus to, bool bySystem, string? note)
    {
        ExtraStatus from = Status;
        Status = to;
        AddDomainEvent(new ProductionExtraStatusChanged(Id, from, to, bySystem, note));
    }
}

/// <summary>KX: raised by every <see cref="ProductionExtra"/> status change (and by its same-status notes); one
/// handler writes the <see cref="ProductionExtraStatusHistory"/> row in the same transaction.</summary>
internal sealed record ProductionExtraStatusChanged(
    Guid ExtraId, ExtraStatus? FromStatus, ExtraStatus ToStatus, bool BySystem, string? Note) : IDomainEvent;

/// <summary>
/// KX (plan §2.3): the insert-only timeline of an extra - the shape of <see cref="ProductionOrderStatusHistory"/>, with
/// the same trigger (UPDATE, DELETE and TRUNCATE refused). A null <see cref="EmployeeId"/> means the system.
/// </summary>
internal sealed class ProductionExtraStatusHistory
{
    private ProductionExtraStatusHistory()
    {
    }

    public Guid Id { get; private set; }
    public Guid ExtraId { get; private set; }
    public ExtraStatus? FromStatus { get; private set; }
    public ExtraStatus ToStatus { get; private set; }
    public DateTime AtUtc { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public string? Note { get; private set; }

    public static ProductionExtraStatusHistory Record(
        Guid extraId, ExtraStatus? fromStatus, ExtraStatus toStatus, DateTime atUtc, Guid? employeeId, string? note) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ExtraId = extraId,
            FromStatus = fromStatus,
            ToStatus = toStatus,
            AtUtc = atUtc,
            EmployeeId = employeeId,
            Note = note,
        };
}
