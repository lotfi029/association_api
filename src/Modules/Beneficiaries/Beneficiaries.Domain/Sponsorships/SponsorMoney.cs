using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Sponsorships;

/// <summary>SPN: a sponsor's payment into a sponsorship (and so its fund). Pending → Approved (another person) adds it to the
/// fund balance; Rejected / Cancelled never count.</summary>
internal sealed class SponsorPayment : Entity, IAuditable
{
    public const string NumberSequence = "spp_number_seq";
    public const string NumberPrefix = "SPP";

    private SponsorPayment()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid SponsorshipId { get; private set; }
    public Guid MemberId { get; private set; }
    public Guid SupplierId { get; private set; }
    public Guid FundId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly PaidOn { get; private set; }
    public SponsorPaymentStatus Status { get; private set; }
    public string? Reference { get; private set; }
    public string? Notes { get; private set; }
    public Guid RecordedBy { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }

    public bool Counts => Status == SponsorPaymentStatus.Approved;

    public static Result<SponsorPayment> Create(
        string number, Guid sponsorshipId, Guid memberId, Guid supplierId, Guid fundId, decimal amount, DateOnly paidOn, string? reference,
        string? notes, Guid recordedBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (sponsorshipId == Guid.Empty || memberId == Guid.Empty || supplierId == Guid.Empty || fundId == Guid.Empty || recordedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0 || amount > 10_000_000)
        {
            return SponsorErrors.AmountInvalid;
        }

        return new SponsorPayment
        {
            Number = number,
            SponsorshipId = sponsorshipId,
            MemberId = memberId,
            SupplierId = supplierId,
            FundId = fundId,
            Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero),
            PaidOn = paidOn,
            Status = SponsorPaymentStatus.Pending,
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            RecordedBy = recordedBy,
        };
    }

    public Result Decide(bool approve, Guid employeeId, string? note, DateTime nowUtc)
    {
        if (Status != SponsorPaymentStatus.Pending)
        {
            return SponsorErrors.PaymentNotPending;
        }

        if (!approve && DomainErrors.Blank(note))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = approve ? SponsorPaymentStatus.Approved : SponsorPaymentStatus.Rejected;
        DecidedBy = employeeId;
        DecidedAtUtc = nowUtc;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Touch();
        return Result.Success();
    }

    public Result Cancel(Guid employeeId, string reason, DateTime nowUtc)
    {
        if (Status != SponsorPaymentStatus.Pending)
        {
            return SponsorErrors.PaymentNotPending;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = SponsorPaymentStatus.Cancelled;
        DecidedBy = employeeId;
        DecidedAtUtc = nowUtc;
        DecisionNote = reason.Trim();
        Touch();
        return Result.Success();
    }
}

/// <summary>SPN: a disbursement order - due rows of one sponsorship, all cash or all goods. Prepared → Approved (another
/// person) → Executed (the fund locked and checked; goods: a Draft stock issue) → Completed (every line confirmed);
/// Cancelled while Prepared or Approved (its due rows are released).</summary>
internal sealed class DisbursementOrder : Entity, IAuditable
{
    public const string NumberSequence = "spo_number_seq";
    public const string NumberPrefix = "SPO";

    private DisbursementOrder()
    {
    }

    public string Number { get; private set; } = null!;
    public Guid SponsorshipId { get; private set; }
    public Guid FundId { get; private set; }
    public OrderKind Kind { get; private set; }
    public OrderStatus Status { get; private set; }
    public decimal Total { get; private set; }
    public string? Notes { get; private set; }
    public Guid PreparedBy { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public Guid? ExecutedBy { get; private set; }
    public DateTime? ExecutedAtUtc { get; private set; }
    public decimal? FundBalanceAtExecution { get; private set; }
    public string? CancelReason { get; private set; }

    /// <summary>PTY: how the money of an executed cash order was found (own money, or the association paid the rest).</summary>
    public OrderChargeChoice ChargeChoice { get; private set; } = OrderChargeChoice.Own;
    public string? ChargeReason { get; private set; }

    public bool IsLive => Status is not OrderStatus.Cancelled;
    public bool IsSpent => Status is OrderStatus.Executed or OrderStatus.Completed;

    public static Result<DisbursementOrder> Create(
        string number, Guid sponsorshipId, Guid fundId, OrderKind kind, decimal total, string? notes, Guid preparedBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (sponsorshipId == Guid.Empty || fundId == Guid.Empty || preparedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(kind) || total < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new DisbursementOrder
        {
            Number = number,
            SponsorshipId = sponsorshipId,
            FundId = fundId,
            Kind = kind,
            Status = OrderStatus.Prepared,
            Total = total,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            PreparedBy = preparedBy,
        };
    }

    public Result Approve(Guid employeeId, DateTime nowUtc)
    {
        if (Status != OrderStatus.Prepared)
        {
            return SponsorErrors.OrderNotPrepared;
        }

        Status = OrderStatus.Approved;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
        Touch();
        return Result.Success();
    }

    public Result Execute(Guid employeeId, decimal fundBalance, DateTime nowUtc) =>
        Execute(employeeId, fundBalance, OrderChargeChoice.Own, null, nowUtc);

    public Result Execute(Guid employeeId, decimal fundBalance, OrderChargeChoice choice, string? reason, DateTime nowUtc)
    {
        if (Status != OrderStatus.Approved)
        {
            return SponsorErrors.OrderNotApproved;
        }

        if (!Enum.IsDefined(choice) || choice == OrderChargeChoice.AssociationPaysRest && DomainErrors.Blank(reason))
        {
            return SponsorErrors.ChargeReasonRequired;
        }

        ChargeChoice = choice;
        ChargeReason = choice == OrderChargeChoice.AssociationPaysRest ? reason!.Trim() : null;

        Status = OrderStatus.Executed;
        ExecutedBy = employeeId;
        ExecutedAtUtc = nowUtc;
        FundBalanceAtExecution = fundBalance;
        Touch();
        return Result.Success();
    }

    public Result Complete()
    {
        if (Status != OrderStatus.Executed)
        {
            return SponsorErrors.OrderNotExecuted;
        }

        Status = OrderStatus.Completed;
        Touch();
        return Result.Success();
    }

    public Result Cancel(string reason)
    {
        if (Status is not (OrderStatus.Prepared or OrderStatus.Approved))
        {
            return SponsorErrors.OrderCannotCancel;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = OrderStatus.Cancelled;
        CancelReason = reason.Trim();
        Touch();
        return Result.Success();
    }
}

/// <summary>SPN: one line of an order = one due occurrence of one assignment, frozen at preparation (the price in force on its
/// due date). The pair (assignment, due date) is on at most one live order (<c>UX_OrderLines_Due_Live</c>). Who pays it:
/// the member, the pool, or the pool as an advance on a late member.</summary>
internal sealed class OrderLine : Entity, IAuditable
{
    private OrderLine()
    {
    }

    public Guid OrderId { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid NeedId { get; private set; }
    public Guid SponsorshipId { get; private set; }

    /// <summary>The need's recipient, copied (SPN-R): a family, or a sponsor (<see cref="RecipientSupplierId"/>).</summary>
    public Guid? FamilyId { get; private set; }
    public Guid? RecipientSupplierId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public DateOnly DueDate { get; private set; }
    public decimal? Quantity { get; private set; }
    public Guid? ItemId { get; private set; }
    public Guid? WarehouseId { get; private set; }
    public decimal Amount { get; private set; }
    public FundedBy FundedBy { get; private set; }
    public Guid? MemberId { get; private set; }

    /// <summary>A copy of the order's liveness, so the unique index can filter on it.</summary>
    public bool IsLiveLine { get; private set; }
    public DeliveryStatus Delivery { get; private set; }
    public Guid? ProofFileId { get; private set; }
    public string? ProofFileName { get; private set; }
    public string? DeliveryNote { get; private set; }
    public Guid? ConfirmedBy { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }

    public static Result<OrderLine> Create(
        Guid orderId, Guid assignmentId, Guid needId, Guid sponsorshipId, Guid? familyId, Guid? recipientSupplierId, Guid? beneficiaryId,
        DateOnly dueDate, decimal? quantity, Guid? itemId, Guid? warehouseId, decimal amount, FundedBy fundedBy, Guid? memberId)
    {
        if (orderId == Guid.Empty || assignmentId == Guid.Empty || needId == Guid.Empty || sponsorshipId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (SponsorRecipient.Check(familyId, recipientSupplierId) is { IsFailure: true } recipient)
        {
            return recipient.Error;
        }

        if (!Enum.IsDefined(fundedBy) || amount < 0 || quantity is <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new OrderLine
        {
            OrderId = orderId,
            AssignmentId = assignmentId,
            NeedId = needId,
            SponsorshipId = sponsorshipId,
            FamilyId = familyId,
            RecipientSupplierId = recipientSupplierId,
            BeneficiaryId = beneficiaryId,
            DueDate = dueDate,
            Quantity = quantity,
            ItemId = itemId,
            WarehouseId = warehouseId,
            Amount = amount,
            FundedBy = fundedBy,
            MemberId = memberId,
            IsLiveLine = true,
            Delivery = DeliveryStatus.Pending,
        };
    }

    public void Release()
    {
        IsLiveLine = false;
        Touch();
    }

    public Result Confirm(bool delivered, Guid? proofFileId, string? proofFileName, string? note, Guid employeeId, DateTime nowUtc)
    {
        if (Delivery != DeliveryStatus.Pending)
        {
            return SponsorErrors.LineConfirmed;
        }

        if (delivered && proofFileId is null)
        {
            return SponsorErrors.ProofRequired;
        }

        if (!delivered && DomainErrors.Blank(note))
        {
            return SponsorErrors.NoteRequired;
        }

        Delivery = delivered ? DeliveryStatus.Delivered : DeliveryStatus.NotReceived;
        ProofFileId = proofFileId;
        ProofFileName = proofFileName;
        DeliveryNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        ConfirmedBy = employeeId;
        ConfirmedAtUtc = nowUtc;
        Touch();
        return Result.Success();
    }
}

/// <summary>SPN: the due dates of a need (pure). One-time: the due date. Repeating: occurrence k = first + k × period, always
/// counted from the first date (the 31st stays the month's last day), up to <paramref name="lastDay"/>.</summary>
internal static class SponsorSchedule
{
    public const int MaxOccurrences = 5000;

    public static DateOnly Occurrence(DateOnly first, DurationUnit unit, int every, int k) => unit switch
    {
        DurationUnit.Day => first.AddDays(every * k),
        DurationUnit.Week => first.AddDays(7 * every * k),
        DurationUnit.Month => first.AddMonths(every * k),
        _ => first.AddYears(every * k),
    };

    /// <summary>The due dates in [from, to] and ≤ <paramref name="lastDay"/>. <paramref name="unit"/> null = one-time.</summary>
    public static IEnumerable<DateOnly> Between(DateOnly first, DurationUnit? unit, int every, DateOnly? lastDay, DateOnly from, DateOnly to)
    {
        if (unit is null || every < 1)
        {
            if (first >= from && first <= to && (lastDay is null || first <= lastDay))
            {
                yield return first;
            }

            yield break;
        }

        for (int k = 0; k < MaxOccurrences; k++)
        {
            DateOnly day = Occurrence(first, unit.Value, every, k);
            if (day > to || lastDay is { } last && day > last)
            {
                yield break;
            }

            if (day >= from)
            {
                yield return day;
            }
        }
    }
}

/// <summary>PTY: who pays an order line - a sponsor's pocket, or (P3) the association for the rest of a short pocket.</summary>
internal enum OrderPayerKind : byte
{
    Member = 1,
    Association = 2,
}

/// <summary>PTY: how an executed order was paid - from the sponsors' own money only, or the association paid what they lacked
/// (the user's choice, same fund, with a reason).</summary>
internal enum OrderChargeChoice : byte
{
    Own = 1,
    AssociationPaysRest = 2,
}

/// <summary>
/// PTY phase 2 - «من دفع», table <c>spn.OrderCharges</c>: one row per (order line, pocket drawn), written when a cash order is
/// executed. A charge holds its pocket's money until the order's Finance expense is posted (then the posted Out rows take
/// over) or rejected / cancelled (then the money is free again). Never changed after it is written.
/// </summary>
internal sealed class OrderCharge : Entity, IAuditable
{
    private OrderCharge()
    {
    }

    public Guid OrderId { get; private set; }
    public Guid OrderLineId { get; private set; }
    public OrderPayerKind PayerKind { get; private set; }
    public Guid? SupplierId { get; private set; }
    public Guid PartyAccountId { get; private set; }
    public Guid FundId { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public decimal Amount { get; private set; }
    public Guid? ForFamilyId { get; private set; }
    public Guid? ForSupplierId { get; private set; }

    public static Result<OrderCharge> Create(
        Guid orderId, Guid orderLineId, OrderPayerKind payerKind, Guid? supplierId, Guid partyAccountId, Guid fundId,
        Guid? sponsorshipId, decimal amount, Guid? forFamilyId, Guid? forSupplierId)
    {
        if (orderId == Guid.Empty || orderLineId == Guid.Empty || fundId == Guid.Empty || partyAccountId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(payerKind) || amount <= 0 || payerKind == OrderPayerKind.Member != supplierId is not null)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new OrderCharge
        {
            OrderId = orderId,
            OrderLineId = orderLineId,
            PayerKind = payerKind,
            SupplierId = supplierId,
            PartyAccountId = partyAccountId,
            FundId = fundId,
            SponsorshipId = sponsorshipId,
            Amount = decimal.Round(amount, 2),
            ForFamilyId = forFamilyId,
            ForSupplierId = forSupplierId,
        };
    }
}
