using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Sponsorships;

/// <summary>
/// SPN: a need a sponsor can carry, recorded in the family file. One-time (one due date) or repeating (due every
/// <see cref="DurationTypeId"/> from <see cref="DueDate"/>, occurrence k always counted from the first date). Cash = an
/// amount; Goods = a quantity of one item from one warehouse. Its money lives in <see cref="NeedCost"/> rows (effective-dated,
/// approved, never edited). Draft → PendingApproval → Approved → Sponsored (an active assignment) → Ended / Cancelled.
/// </summary>
internal sealed class SponsorNeed : Entity, IAuditable
{
    public const string NumberSequence = "sne_number_seq";
    public const string NumberPrefix = "SNE";

    private SponsorNeed()
    {
    }

    public string Number { get; private set; } = null!;
    /// <summary>The family the need is for; null when the recipient is a sponsor (SPN-R).</summary>
    public Guid? FamilyId { get; private set; }

    /// <summary>SPN-R: the sponsor (a donor supplier) the need is for; exactly one of this and <see cref="FamilyId"/>.</summary>
    public Guid? RecipientSupplierId { get; private set; }

    public Guid? BeneficiaryId { get; private set; }
    /// <summary>NWF (Q2): the case-study line link is gone - cleared by the migration and never written again. The column
    /// stays (an event payload still names it, K0).</summary>
    public Guid? NeedLineId { get; private set; }
    public string TitleAr { get; private set; } = null!;
    public SponsorNeedKind Kind { get; private set; }
    public SponsorNeedNature Nature { get; private set; }
    public Guid? DurationTypeId { get; private set; }
    public DateOnly DueDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public Guid? ItemId { get; private set; }
    public Guid? WarehouseId { get; private set; }
    public PriceSource PriceSource { get; private set; }
    public SponsorNeedStatus Status { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public Guid? SubmittedBy { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public string? EndReason { get; private set; }
    public DateOnly? EndedOn { get; private set; }

    public bool ForSponsor => RecipientSupplierId is not null;

    public bool IsClosed => Status is SponsorNeedStatus.Ended or SponsorNeedStatus.Cancelled;

    public static Result<SponsorNeed> Create(
        string number, Guid? familyId, Guid? recipientSupplierId, Guid? beneficiaryId, string titleAr, SponsorNeedKind kind,
        SponsorNeedNature nature, Guid? durationTypeId, DateOnly dueDate, DateOnly? endDate, Guid? itemId, Guid? warehouseId,
        PriceSource priceSource, string? notes, Guid createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (createdBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (SponsorRecipient.Check(familyId, recipientSupplierId) is { IsFailure: true } recipient)
        {
            return recipient.Error;
        }

        var need = new SponsorNeed
        {
            Number = number,
            FamilyId = familyId,
            RecipientSupplierId = recipientSupplierId,
            CreatedBy = createdBy,
            Status = SponsorNeedStatus.Draft,
        };
        Result set = need.Set(beneficiaryId, titleAr, kind, nature, durationTypeId, dueDate, endDate, itemId, warehouseId, priceSource, notes);
        return set.IsFailure ? set.Error : need;
    }

    /// <summary>Draft only: every field but the recipient.</summary>
    public Result Update(
        Guid? beneficiaryId, string titleAr, SponsorNeedKind kind, SponsorNeedNature nature, Guid? durationTypeId,
        DateOnly dueDate, DateOnly? endDate, Guid? itemId, Guid? warehouseId, PriceSource priceSource, string? notes)
    {
        if (Status != SponsorNeedStatus.Draft)
        {
            return SponsorErrors.NeedNotDraft;
        }

        return Set(beneficiaryId, titleAr, kind, nature, durationTypeId, dueDate, endDate, itemId, warehouseId, priceSource, notes);
    }

    private Result Set(
        Guid? beneficiaryId, string titleAr, SponsorNeedKind kind, SponsorNeedNature nature, Guid? durationTypeId,
        DateOnly dueDate, DateOnly? endDate, Guid? itemId, Guid? warehouseId, PriceSource priceSource, string? notes)
    {
        if (DomainErrors.Blank(titleAr))
        {
            return DomainErrors.NameRequired;
        }

        if (!Enum.IsDefined(kind) || !Enum.IsDefined(nature) || !Enum.IsDefined(priceSource))
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (kind == SponsorNeedKind.Repeating && durationTypeId is null)
        {
            return DomainErrors.IdRequired;
        }

        if (ForSponsor && beneficiaryId is not null)
        {
            return SponsorErrors.SponsorRecipientNoPerson;
        }

        if (kind == SponsorNeedKind.OneTime && endDate is not null)
        {
            return SponsorErrors.OneTimeNoEnd;
        }

        if (endDate is { } end && end < dueDate)
        {
            return SponsorErrors.EndBeforeDue;
        }

        if (nature == SponsorNeedNature.Goods && (itemId is null || warehouseId is null))
        {
            return SponsorErrors.ItemRequired;
        }

        if (nature == SponsorNeedNature.Cash && (itemId is not null || warehouseId is not null || priceSource == PriceSource.Inventory))
        {
            return SponsorErrors.ItemNotAllowed;
        }

        BeneficiaryId = beneficiaryId;
        TitleAr = titleAr.Trim();
        Kind = kind;
        Nature = nature;
        DurationTypeId = kind == SponsorNeedKind.Repeating ? durationTypeId : null;
        DueDate = dueDate;
        EndDate = endDate;
        ItemId = itemId;
        WarehouseId = warehouseId;
        PriceSource = priceSource;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
        return Result.Success();
    }

    public Result Submit(Guid employeeId)
    {
        if (Status != SponsorNeedStatus.Draft)
        {
            return SponsorErrors.NeedNotDraft;
        }

        Status = SponsorNeedStatus.PendingApproval;
        SubmittedBy = employeeId;
        Touch();
        return Result.Success();
    }

    /// <summary>Back to Draft (a rejection, or the submitter withdrawing it).</summary>
    public Result ReturnToDraft()
    {
        if (Status != SponsorNeedStatus.PendingApproval)
        {
            return SponsorErrors.NeedNotPending;
        }

        Status = SponsorNeedStatus.Draft;
        Touch();
        return Result.Success();
    }

    public Result Approve(Guid employeeId, DateTime nowUtc)
    {
        if (Status != SponsorNeedStatus.PendingApproval)
        {
            return SponsorErrors.NeedNotPending;
        }

        Status = SponsorNeedStatus.Approved;
        ApprovedBy = employeeId;
        ApprovedAtUtc = nowUtc;
        Touch();
        return Result.Success();
    }

    /// <summary>An active assignment exists (Approved → Sponsored), or the last one ended (Sponsored → Approved).</summary>
    public void MarkSponsored(bool sponsored)
    {
        if (sponsored && Status == SponsorNeedStatus.Approved)
        {
            Status = SponsorNeedStatus.Sponsored;
            Touch();
        }
        else if (!sponsored && Status == SponsorNeedStatus.Sponsored)
        {
            Status = SponsorNeedStatus.Approved;
            Touch();
        }
    }

    /// <summary>Ended from <paramref name="on"/> (a later due date is not owed). Cancelled when it never got approved.</summary>
    public Result End(DateOnly on, string reason)
    {
        if (IsClosed)
        {
            return SponsorErrors.NeedClosed;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = Status is SponsorNeedStatus.Draft or SponsorNeedStatus.PendingApproval ? SponsorNeedStatus.Cancelled : SponsorNeedStatus.Ended;
        EndedOn = on;
        EndReason = reason.Trim();
        if (EndDate is null || EndDate > on)
        {
            EndDate = on; // before the due date = no due at all
        }

        Touch();
        return Result.Success();
    }

    /// <summary>The last day a due date counts: the need's own end, or the day before it ended.</summary>
    public DateOnly? LastDueDay => Status == SponsorNeedStatus.Ended && EndedOn is { } ended
        ? (EndDate is { } end && end < ended ? end : ended)
        : EndDate;
}

/// <summary>
/// SPN: one effective-dated money row of a need. <see cref="NeedCostKind.Cost"/> = the need's cost (cash: an amount;
/// goods: a quantity × a unit price); <see cref="NeedCostKind.CashAlternative"/> = for a goods need, the cash a sponsor
/// pays instead (the family still gets the goods). Proposed → Approved / Rejected by someone else; an approved row is never
/// changed, so earlier due dates keep their price.
/// </summary>
internal sealed class NeedCost : Entity, IAuditable
{
    private NeedCost()
    {
    }

    public Guid NeedId { get; private set; }
    public NeedCostKind Kind { get; private set; }
    public decimal? Quantity { get; private set; }
    public decimal? UnitPrice { get; private set; }
    public decimal Amount { get; private set; }
    public PriceSource PriceSource { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public ChangeStatus Status { get; private set; }
    public string? Reason { get; private set; }
    public Guid ProposedBy { get; private set; }
    public DateTime ProposedAtUtc { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTime? DecidedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }

    public static Result<NeedCost> Propose(
        Guid needId, NeedCostKind kind, decimal? quantity, decimal? unitPrice, decimal? amount, PriceSource priceSource,
        DateOnly effectiveFrom, string? reason, Guid proposedBy, DateTime nowUtc)
    {
        if (needId == Guid.Empty || proposedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(kind) || !Enum.IsDefined(priceSource))
        {
            return DomainErrors.ValueOutOfRange;
        }

        decimal total;
        if (quantity is { } q && unitPrice is { } p)
        {
            if (q <= 0 || p < 0)
            {
                return SponsorErrors.AmountInvalid;
            }

            total = Math.Round(q * p, 2, MidpointRounding.AwayFromZero);
        }
        else if (amount is { } a && quantity is null && unitPrice is null)
        {
            total = Math.Round(a, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            return SponsorErrors.AmountInvalid;
        }

        if (total <= 0 || total > 10_000_000 || quantity is > 1_000_000_000)
        {
            return SponsorErrors.AmountInvalid;
        }

        return new NeedCost
        {
            NeedId = needId,
            Kind = kind,
            Quantity = quantity,
            UnitPrice = unitPrice,
            Amount = total,
            PriceSource = priceSource,
            EffectiveFrom = effectiveFrom,
            Status = ChangeStatus.Proposed,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            ProposedBy = proposedBy,
            ProposedAtUtc = nowUtc,
        };
    }

    /// <summary>APPROVALS-REMOVED: whoever manages the need applies a proposed cost in one action; a date already past
    /// applies from <paramref name="today"/> (what has passed keeps its old price).</summary>
    public Result Apply(Guid employeeId, DateOnly today, DateTime nowUtc)
    {
        if (Status != ChangeStatus.Proposed)
        {
            return SponsorErrors.CostNotProposed;
        }

        if (EffectiveFrom < today)
        {
            EffectiveFrom = today;
        }

        return Decide(true, employeeId, null, nowUtc);
    }

    public Result Decide(bool approve, Guid employeeId, string? note, DateTime nowUtc)
    {
        if (Status != ChangeStatus.Proposed)
        {
            return SponsorErrors.CostNotProposed;
        }

        Status = approve ? ChangeStatus.Approved : ChangeStatus.Rejected;
        DecidedBy = employeeId;
        DecidedAtUtc = nowUtc;
        DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Touch();
        return Result.Success();
    }
}
