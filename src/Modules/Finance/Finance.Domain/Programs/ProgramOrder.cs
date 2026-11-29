using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Programs;

/// <summary>SE-3: an order's life. Prepared → Approved → Completed (every line confirmed); Prepared → Cancelled.</summary>
internal enum ProgramOrderStatus : byte
{
    Prepared = 1,
    Approved = 2,
    Completed = 3,
    Cancelled = 4,
}

/// <summary>SE-3: where a line's value comes from, decided when the order is prepared.</summary>
internal enum LineFunding : byte
{
    /// <summary>Cash: the earmarked sponsors' own balances cover their shares; any rest comes from the pool.</summary>
    Sponsor = 1,

    /// <summary>Cash: nobody earmarks the beneficiary - the pool pays.</summary>
    Pool = 2,

    /// <summary>Cash: an earmarked sponsor is behind - the pool advances his part and a debt is recorded on him.</summary>
    PoolAdvance = 3,

    /// <summary>Goods: from the program item's warehouse stock.</summary>
    Stock = 4,
}

/// <summary>SE-3: a line's delivery state. Delivered needs a proof; NotReceived needs a note.</summary>
internal enum DeliveryState : byte
{
    Pending = 1,
    Delivered = 2,
    NotReceived = 3,
}

/// <summary>SE-3 (sponsor engine): «أمر صرف» - a selection of due rows (or one emergency row) to pay or hand out. Prepared by
/// one person, approved by another (maker-checker). Approval creates the money documents (one PendingApproval expense per
/// cash line) or asks Inventory for draft stock issues (goods). Never deleted (BR-007): a Prepared order is cancelled.</summary>
internal sealed class ProgramOrder : Entity, IAuditable
{
    public const int MaxLines = 500;

    private ProgramOrder()
    {
    }

    public string Number { get; private set; } = string.Empty;
    public Guid ProgramId { get; private set; }
    public Guid FundId { get; private set; }
    public SupportKind Kind { get; private set; }
    public bool IsEmergency { get; private set; }
    public string? Reason { get; private set; }
    public ProgramOrderStatus Status { get; private set; }
    public Guid PreparedBy { get; private set; }
    public DateTime PreparedAtUtc { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public Guid? AccountId { get; private set; }
    public Guid? CancelledBy { get; private set; }
    public DateTime? CancelledAtUtc { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    public bool IsOpen => Status is ProgramOrderStatus.Prepared or ProgramOrderStatus.Approved;

    public static Result<ProgramOrder> Create(
        string number, Guid programId, Guid fundId, SupportKind kind, bool isEmergency, string? reason, Guid preparedBy, DateTime nowUtc)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (programId == Guid.Empty || fundId == Guid.Empty || preparedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(kind))
        {
            return DomainErrors.ValueInvalid;
        }

        string? why = SupportProgram.Trim(reason, 500);
        if (isEmergency && why is null)
        {
            return ProgramErrors.ReasonRequired;
        }

        return new ProgramOrder
        {
            Number = number,
            ProgramId = programId,
            FundId = fundId,
            Kind = kind,
            IsEmergency = isEmergency,
            Reason = why,
            Status = ProgramOrderStatus.Prepared,
            PreparedBy = preparedBy,
            PreparedAtUtc = nowUtc,
        };
    }

    public Result Approve(Guid by, DateTime nowUtc, Guid? accountId)
    {
        if (Status != ProgramOrderStatus.Prepared)
        {
            return ProgramErrors.OrderInvalidTransition;
        }

        if (by == PreparedBy)
        {
            return ProgramErrors.OrderSelfApproval;
        }

        Status = ProgramOrderStatus.Approved;
        ApprovedBy = by;
        ApprovedAtUtc = nowUtc;
        AccountId = accountId;
        Touch();
        return Result.Success();
    }

    public Result Cancel(Guid by, DateTime nowUtc, string? reason)
    {
        if (Status != ProgramOrderStatus.Prepared)
        {
            return ProgramErrors.OrderInvalidTransition;
        }

        string? why = SupportProgram.Trim(reason, 500);
        if (why is null)
        {
            return ProgramErrors.ReasonRequired;
        }

        Status = ProgramOrderStatus.Cancelled;
        CancelledBy = by;
        CancelledAtUtc = nowUtc;
        CancelReason = why;
        Touch();
        return Result.Success();
    }

    public Result Complete(DateTime nowUtc)
    {
        if (Status != ProgramOrderStatus.Approved)
        {
            return ProgramErrors.OrderInvalidTransition;
        }

        Status = ProgramOrderStatus.Completed;
        CompletedAtUtc = nowUtc;
        Touch();
        return Result.Success();
    }
}

/// <summary>SE-3: one row of an order - one due occurrence (<see cref="SupportEntryId"/> + <see cref="DueDate"/>) or the one
/// emergency row. The value and its funding are frozen when the order is prepared. A cancelled order's lines go inactive, so
/// their occurrences can be ordered again (the unique index counts active lines only).</summary>
internal sealed class ProgramOrderLine : Entity, IAuditable
{
    public const int NoteMax = 500;

    private ProgramOrderLine()
    {
    }

    public Guid OrderId { get; private set; }
    public Guid ProgramId { get; private set; }
    public Guid EnrollmentId { get; private set; }
    public Guid FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? SupportEntryId { get; private set; }
    public DateOnly? DueDate { get; private set; }
    public Guid? NeedLineId { get; private set; }
    public SupportKind Kind { get; private set; }
    public decimal? Amount { get; private set; }
    public Guid? ProgramItemId { get; private set; }
    public Guid? ItemId { get; private set; }
    public Guid? WarehouseId { get; private set; }
    public decimal? Quantity { get; private set; }
    public decimal? UnitValue { get; private set; }
    public decimal Value { get; private set; }
    public LineFunding Funding { get; private set; }
    public decimal PoolPart { get; private set; }
    public decimal DebtAmount { get; private set; }
    public Guid? TransactionId { get; private set; }
    public Guid? IssueGroupId { get; private set; }
    public DeliveryState Delivery { get; private set; }
    public string? DeliveryNote { get; private set; }
    public Guid? DeliveredBy { get; private set; }
    public DateTime? DeliveredAtUtc { get; private set; }
    public string? ProofPath { get; private set; }
    public string? ProofFileName { get; private set; }
    public string? ProofContentType { get; private set; }

    public static Result<ProgramOrderLine> Cash(
        ProgramOrder order, ProgramEnrollment enrollment, Guid? supportEntryId, DateOnly? dueDate, Guid? needLineId, decimal amount,
        LineFunding funding, decimal poolPart, decimal debt)
    {
        if (amount <= 0 || amount > SupportEntry.MaxAmount || poolPart < 0 || debt < 0 || funding is LineFunding.Stock)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<ProgramOrderLine> line = New(order, enrollment, supportEntryId, dueDate, needLineId, SupportKind.Cash);
        if (line.IsFailure)
        {
            return line;
        }

        ProgramOrderLine l = line.Value!;
        l.Amount = decimal.Round(amount, 2);
        l.Value = l.Amount.Value;
        l.Funding = funding;
        l.PoolPart = decimal.Round(poolPart, 2);
        l.DebtAmount = decimal.Round(debt, 2);
        return l;
    }

    public static Result<ProgramOrderLine> Goods(
        ProgramOrder order, ProgramEnrollment enrollment, Guid? supportEntryId, DateOnly? dueDate, Guid? needLineId, ProgramItem item,
        decimal quantity, decimal? unitValue)
    {
        if (quantity <= 0 || quantity > SupportEntry.MaxQuantity || unitValue is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Result<ProgramOrderLine> line = New(order, enrollment, supportEntryId, dueDate, needLineId, SupportKind.Goods);
        if (line.IsFailure)
        {
            return line;
        }

        ProgramOrderLine l = line.Value!;
        l.ProgramItemId = item.Id;
        l.ItemId = item.ItemId;
        l.WarehouseId = item.WarehouseId;
        l.Quantity = decimal.Round(quantity, 3);
        l.UnitValue = unitValue is decimal u ? decimal.Round(u, 6) : null;
        l.Value = decimal.Round(l.Quantity.Value * (unitValue ?? 0m), 2);
        l.Funding = LineFunding.Stock;
        return l;
    }

    private static Result<ProgramOrderLine> New(
        ProgramOrder order, ProgramEnrollment enrollment, Guid? supportEntryId, DateOnly? dueDate, Guid? needLineId, SupportKind kind)
    {
        if (order.Kind != kind || enrollment.ProgramId != order.ProgramId)
        {
            return ProgramErrors.OrderKindMismatch;
        }

        if (supportEntryId is null != dueDate is null || order.IsEmergency != supportEntryId is null)
        {
            return DomainErrors.ValueInvalid;
        }

        return new ProgramOrderLine
        {
            OrderId = order.Id,
            ProgramId = order.ProgramId,
            EnrollmentId = enrollment.Id,
            FamilyId = enrollment.FamilyId,
            BeneficiaryId = enrollment.BeneficiaryId,
            SupportEntryId = supportEntryId,
            DueDate = dueDate,
            NeedLineId = needLineId,
            Kind = kind,
            Delivery = DeliveryState.Pending,
        };
    }

    /// <summary>SE-4: the approver may correct a goods line's unit value (the program price, else the stock rate) before approval.</summary>
    public Result SetUnitValue(decimal unitValue)
    {
        if (Kind != SupportKind.Goods || TransactionId is not null || IssueGroupId is not null)
        {
            return DomainErrors.ValueInvalid;
        }

        if (unitValue < 0 || unitValue > SupportEntry.MaxAmount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        UnitValue = decimal.Round(unitValue, 6);
        Value = decimal.Round(Quantity!.Value * UnitValue.Value, 2);
        Touch();
        return Result.Success();
    }

    public void LinkTransaction(Guid transactionId) => TransactionId = transactionId;

    public void LinkIssueGroup(Guid groupId) => IssueGroupId = groupId;

    /// <summary>A cancelled order frees its occurrences.</summary>
    public void Release() => SetActive(false);

    public Result Confirm(DeliveryState state, string? note, Guid by, DateTime nowUtc, string? proofPath, string? proofName, string? proofType)
    {
        if (Delivery != DeliveryState.Pending)
        {
            return ProgramErrors.LineConfirmed;
        }

        string? text = SupportProgram.Trim(note, NoteMax);
        if (state == DeliveryState.Delivered && proofPath is null)
        {
            return ProgramErrors.ProofRequired;
        }

        if (state == DeliveryState.NotReceived && text is null)
        {
            return ProgramErrors.NoteRequired;
        }

        if (state == DeliveryState.Pending || !Enum.IsDefined(state))
        {
            return DomainErrors.ValueInvalid;
        }

        Delivery = state;
        DeliveryNote = text;
        DeliveredBy = by;
        DeliveredAtUtc = nowUtc;
        ProofPath = proofPath;
        ProofFileName = proofName;
        ProofContentType = proofType;
        Touch();
        return Result.Success();
    }
}

/// <summary>SE-3: what one earmarked sponsor's share of a cash line takes from him (<see cref="Amount"/>); the part his balance
/// could not cover was advanced by the pool and is recorded as his debt (<see cref="DebtAmount"/>). His later contributions
/// settle it: a sponsor's balance = his approved contributions − his live charges, negative while he owes.</summary>
internal sealed class ProgramOrderCharge : Entity, IAuditable
{
    private ProgramOrderCharge()
    {
    }

    public Guid LineId { get; private set; }
    public Guid ProgramId { get; private set; }
    public Guid ProgramSponsorId { get; private set; }
    public Guid SponsorSupplierId { get; private set; }
    public decimal Amount { get; private set; }
    public decimal DebtAmount { get; private set; }

    public static Result<ProgramOrderCharge> Create(ProgramOrderLine line, ProgramSponsor sponsor, decimal amount, decimal debt)
    {
        if (amount <= 0 || debt < 0 || debt > amount)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProgramOrderCharge
        {
            LineId = line.Id,
            ProgramId = line.ProgramId,
            ProgramSponsorId = sponsor.Id,
            SponsorSupplierId = sponsor.SponsorSupplierId,
            Amount = decimal.Round(amount, 2),
            DebtAmount = decimal.Round(debt, 2),
        };
    }

    public void Release() => SetActive(false);
}

/// <summary>SE-4: goods a sponsor brought for a program (in-kind supply). Finance records it; Inventory makes a Draft
/// donation receipt into the item's warehouse (event <c>ProgramGoodsDonated</c>). Its <see cref="Value"/> (quantity × unit
/// value - the program price, else the item's stock value, unless given) counts toward the sponsor's commitment once that
/// receipt is submitted; a cancelled receipt makes it void. Never deleted.</summary>
internal sealed class ProgramGoodsContribution : Entity, IAuditable
{
    public const decimal MaxQuantity = 1_000_000m;

    private ProgramGoodsContribution()
    {
    }

    public Guid ProgramId { get; private set; }
    public Guid SponsorSupplierId { get; private set; }
    public Guid ProgramItemId { get; private set; }
    public Guid ItemId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal UnitValue { get; private set; }
    public decimal Value { get; private set; }
    public DateOnly ReceivedOn { get; private set; }
    public string? Notes { get; private set; }
    public Guid RecordedBy { get; private set; }

    public static Result<ProgramGoodsContribution> Create(
        Guid programId, Guid sponsorSupplierId, ProgramItem item, decimal quantity, decimal unitValue, DateOnly receivedOn, string? notes,
        Guid recordedBy)
    {
        if (programId == Guid.Empty || sponsorSupplierId == Guid.Empty || recordedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (quantity <= 0 || quantity > MaxQuantity || unitValue <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProgramGoodsContribution
        {
            ProgramId = programId,
            SponsorSupplierId = sponsorSupplierId,
            ProgramItemId = item.Id,
            ItemId = item.ItemId,
            WarehouseId = item.WarehouseId,
            Quantity = decimal.Round(quantity, 3),
            UnitValue = decimal.Round(unitValue, 6),
            Value = decimal.Round(quantity * unitValue, 2),
            ReceivedOn = receivedOn,
            Notes = SupportProgram.Trim(notes, 500),
            RecordedBy = recordedBy,
        };
    }
}
