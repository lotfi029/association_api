using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Sponsorships;

/// <summary>
/// SPN: a direct sponsorship (one sponsor pays the full cost of every need assigned to it) or a batch (many sponsors:
/// a fixed amount every period into the batch pool, or responsible for the needs assigned to them). Each sponsorship is
/// linked to one Finance fund (picked, or created for it). Draft → Active ⇄ Suspended → Closed (a reason).
/// </summary>
internal sealed class Sponsorship : Entity, IAuditable
{
    public const string NumberSequence = "sps_number_seq";
    public const string NumberPrefix = "SPS";

    private Sponsorship()
    {
    }

    public string Number { get; private set; } = null!;
    public SponsorshipType Type { get; private set; }
    public string NameAr { get; private set; } = null!;
    public Guid FundId { get; private set; }
    public int? TargetFamilies { get; private set; }
    public SponsorshipStatus Status { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public string? CloseReason { get; private set; }
    public DateOnly? ClosedOn { get; private set; }

    public bool IsLive => Status is SponsorshipStatus.Active or SponsorshipStatus.Suspended;

    public static Result<Sponsorship> Create(
        string number, SponsorshipType type, string nameAr, Guid fundId, int? targetFamilies, DateOnly startDate, DateOnly? endDate,
        string? notes, Guid createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (fundId == Guid.Empty || createdBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(type))
        {
            return DomainErrors.ValueOutOfRange;
        }

        var sponsorship = new Sponsorship { Number = number, Type = type, CreatedBy = createdBy, Status = SponsorshipStatus.Draft };
        Result set = sponsorship.Set(nameAr, fundId, targetFamilies, startDate, endDate, notes);
        return set.IsFailure ? set.Error : sponsorship;
    }

    /// <summary>Draft: everything but the type. Live: the name, target, end date and notes (the start stays). The pocket never changes.</summary>
    public Result Update(string nameAr, int? targetFamilies, DateOnly startDate, DateOnly? endDate, string? notes)
    {
        if (Status == SponsorshipStatus.Closed)
        {
            return SponsorErrors.SponsorshipClosed;
        }

        return Status == SponsorshipStatus.Draft
            ? Set(nameAr, FundId, targetFamilies, startDate, endDate, notes)
            : Set(nameAr, FundId, targetFamilies, StartDate, endDate, notes);
    }

    private Result Set(string nameAr, Guid fundId, int? targetFamilies, DateOnly startDate, DateOnly? endDate, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (targetFamilies is < 1 or > 100_000)
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (endDate is { } end && end < startDate)
        {
            return SponsorErrors.EndBeforeDue;
        }

        NameAr = nameAr.Trim();
        FundId = fundId;
        TargetFamilies = targetFamilies;
        StartDate = startDate;
        EndDate = endDate;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
        return Result.Success();
    }

    public Result Activate()
    {
        if (Status != SponsorshipStatus.Draft)
        {
            return SponsorErrors.SponsorshipNotDraft;
        }

        Status = SponsorshipStatus.Active;
        Touch();
        return Result.Success();
    }

    public Result Suspend()
    {
        if (Status != SponsorshipStatus.Active)
        {
            return SponsorErrors.SponsorshipNotActive;
        }

        Status = SponsorshipStatus.Suspended;
        Touch();
        return Result.Success();
    }

    public Result Resume()
    {
        if (Status != SponsorshipStatus.Suspended)
        {
            return SponsorErrors.SponsorshipNotActive;
        }

        Status = SponsorshipStatus.Active;
        Touch();
        return Result.Success();
    }

    public Result Close(DateOnly on, string reason)
    {
        if (Status == SponsorshipStatus.Closed)
        {
            return SponsorErrors.SponsorshipClosed;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = SponsorshipStatus.Closed;
        CloseReason = reason.Trim();
        ClosedOn = on;
        if (EndDate is null || EndDate > on)
        {
            EndDate = on; // before the start = no dues at all (SPN review)
        }

        Touch();
        return Result.Success();
    }
}

/// <summary>SPN: one sponsor (a non-vendor supplier) of a sponsorship. Full = the direct sponsor; Fixed = a fixed amount every
/// <see cref="DurationTypeId"/> into the batch pool (history in <see cref="MemberAmount"/>); Responsible = the actual cost of the
/// needs assigned to him.</summary>
internal sealed class SponsorshipMember : Entity, IAuditable
{
    private SponsorshipMember()
    {
    }

    public Guid SponsorshipId { get; private set; }
    public Guid SupplierId { get; private set; }
    public MemberShare Share { get; private set; }
    public PaysIn PaysIn { get; private set; }
    public Guid? DurationTypeId { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public MemberStatus Status { get; private set; }
    public string? EndReason { get; private set; }
    public string? Notes { get; private set; }

    public static Result<SponsorshipMember> Create(
        Guid sponsorshipId, Guid supplierId, MemberShare share, PaysIn paysIn, Guid? durationTypeId, DateOnly startDate, DateOnly? endDate,
        string? notes)
    {
        if (sponsorshipId == Guid.Empty || supplierId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(share) || !Enum.IsDefined(paysIn))
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (share == MemberShare.Fixed && durationTypeId is null)
        {
            return SponsorErrors.FixedAmountRequired;
        }

        if (endDate is { } end && end < startDate)
        {
            return SponsorErrors.EndBeforeDue;
        }

        return new SponsorshipMember
        {
            SponsorshipId = sponsorshipId,
            SupplierId = supplierId,
            Share = share,
            PaysIn = paysIn,
            DurationTypeId = share == MemberShare.Fixed ? durationTypeId : null,
            StartDate = startDate,
            EndDate = endDate,
            Status = MemberStatus.Active,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
        };
    }

    public Result Update(PaysIn paysIn, DateOnly? endDate, string? notes)
    {
        if (Status == MemberStatus.Ended)
        {
            return SponsorErrors.MemberEnded;
        }

        if (!Enum.IsDefined(paysIn))
        {
            return DomainErrors.ValueOutOfRange;
        }

        if (endDate is { } end && end < StartDate)
        {
            return SponsorErrors.EndBeforeDue;
        }

        PaysIn = paysIn;
        EndDate = endDate;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Touch();
        return Result.Success();
    }

    public Result End(DateOnly on, string reason)
    {
        if (Status == MemberStatus.Ended)
        {
            return SponsorErrors.MemberEnded;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = MemberStatus.Ended;
        EndReason = reason.Trim();
        if (EndDate is null || EndDate > on)
        {
            EndDate = on; // before the start = no dues at all (SPN review)
        }

        Touch();
        return Result.Success();
    }

    public bool IsActiveOn(DateOnly day) => day >= StartDate && (EndDate is null || day <= EndDate);
}

/// <summary>SPN: one effective-dated fixed amount of a Fixed member. Never edited; a change is a new row.</summary>
internal sealed class MemberAmount : Entity, IAuditable
{
    private MemberAmount()
    {
    }

    public Guid MemberId { get; private set; }
    public decimal Amount { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public string? Reason { get; private set; }
    public Guid CreatedBy { get; private set; }

    public static Result<MemberAmount> Create(Guid memberId, decimal amount, DateOnly effectiveFrom, string? reason, Guid createdBy)
    {
        if (memberId == Guid.Empty || createdBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (amount <= 0 || amount > 10_000_000)
        {
            return SponsorErrors.AmountInvalid;
        }

        return new MemberAmount
        {
            MemberId = memberId,
            Amount = Math.Round(amount, 2, MidpointRounding.AwayFromZero),
            EffectiveFrom = effectiveFrom,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            CreatedBy = createdBy,
        };
    }
}

/// <summary>SPN: an approved need assigned to a sponsorship (and, in a batch, optionally to a responsible member) from a date.
/// The hub: dues are built from it. Ended (never deleted) when the need, the family or the sponsorship ends.</summary>
internal sealed class NeedAssignment : Entity, IAuditable
{
    private NeedAssignment()
    {
    }

    public Guid NeedId { get; private set; }
    public Guid SponsorshipId { get; private set; }

    /// <summary>The need's recipient, copied (SPN-R): a family, or a sponsor (<see cref="RecipientSupplierId"/>).</summary>
    public Guid? FamilyId { get; private set; }
    public Guid? RecipientSupplierId { get; private set; }
    public Guid? MemberId { get; private set; }
    public DateOnly FromDate { get; private set; }
    public DateOnly? ToDate { get; private set; }
    public AssignmentSource Source { get; private set; }
    public AssignmentStatus Status { get; private set; }
    public string? EndReason { get; private set; }
    public Guid AssignedBy { get; private set; }

    public static Result<NeedAssignment> Create(
        Guid needId, Guid sponsorshipId, Guid? familyId, Guid? recipientSupplierId, Guid? memberId, DateOnly fromDate,
        AssignmentSource source, Guid assignedBy)
    {
        if (needId == Guid.Empty || sponsorshipId == Guid.Empty || assignedBy == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (SponsorRecipient.Check(familyId, recipientSupplierId) is { IsFailure: true } recipient)
        {
            return recipient.Error;
        }

        if (!Enum.IsDefined(source))
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new NeedAssignment
        {
            NeedId = needId,
            SponsorshipId = sponsorshipId,
            FamilyId = familyId,
            RecipientSupplierId = recipientSupplierId,
            MemberId = memberId,
            FromDate = fromDate,
            Source = source,
            Status = AssignmentStatus.Active,
            AssignedBy = assignedBy,
        };
    }

    /// <summary>A batch only: move the need to another responsible member, or to the pool (null).</summary>
    public Result Reassign(Guid? memberId)
    {
        if (Status == AssignmentStatus.Ended)
        {
            return SponsorErrors.AssignmentEnded;
        }

        MemberId = memberId;
        Touch();
        return Result.Success();
    }

    /// <summary>Ended from <paramref name="on"/>: the last day a due counts is <paramref name="on"/>.</summary>
    public Result End(DateOnly on, string reason)
    {
        if (Status == AssignmentStatus.Ended)
        {
            return SponsorErrors.AssignmentEnded;
        }

        if (DomainErrors.Blank(reason))
        {
            return SponsorErrors.ReasonRequired;
        }

        Status = AssignmentStatus.Ended;
        ToDate = on; // before FromDate = the assignment never covered a day
        EndReason = reason.Trim();
        Touch();
        return Result.Success();
    }
}
