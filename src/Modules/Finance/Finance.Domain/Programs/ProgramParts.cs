using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Programs;

/// <summary>SE-1: one good a program can give. <see cref="Price"/> null = the item's own valuation rate (owner answer:
/// the item's price or one the program sets); <see cref="WarehouseId"/> is where it is issued from (set per item).
/// Removing an item deactivates the row (BR-007).</summary>
internal sealed class ProgramItem : Entity, IAuditable
{
    private ProgramItem()
    {
    }

    public Guid ProgramId { get; private set; }
    public Guid ItemId { get; private set; }
    public decimal? Price { get; private set; }
    public Guid WarehouseId { get; private set; }

    public static Result<ProgramItem> Create(Guid programId, Guid itemId, decimal? price, Guid warehouseId)
    {
        if (programId == Guid.Empty || itemId == Guid.Empty || warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (price is <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new ProgramItem { ProgramId = programId, ItemId = itemId, Price = price, WarehouseId = warehouseId };
    }

    public Result Update(decimal? price, Guid warehouseId)
    {
        if (warehouseId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (price is <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        Price = price;
        WarehouseId = warehouseId;
        Touch();
        return Result.Success();
    }

    public void Remove() => SetActive(false);
}

/// <summary>SE-1: a sponsor's monthly commitment to a program (owner answer: sponsor commitments are monthly).
/// <see cref="IsEarmarked"/> keeps his money for the beneficiaries he shares; otherwise it goes to the pool. A commitment
/// moved in from a monthly sponsorship (<see cref="SponsorshipId"/>) follows that sponsorship's lifecycle.</summary>
internal sealed class ProgramSponsor : Entity, IAuditable
{
    private ProgramSponsor()
    {
    }

    public Guid ProgramId { get; private set; }
    public Guid SponsorSupplierId { get; private set; }
    public CommitmentKind Kind { get; private set; }
    public decimal MonthlyAmount { get; private set; }
    public DateOnly StartMonth { get; private set; }
    public DateOnly? EndMonth { get; private set; }
    public bool IsEarmarked { get; private set; }
    public CommitmentStatus Status { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public string? Notes { get; private set; }

    public bool IsLinked => SponsorshipId is not null;

    public static Result<ProgramSponsor> Create(
        Guid programId, Guid sponsorSupplierId, CommitmentKind kind, decimal monthlyAmount, DateOnly startMonth, DateOnly? endMonth,
        bool isEarmarked, Guid? sponsorshipId, string? notes)
    {
        if (programId == Guid.Empty || sponsorSupplierId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (!Enum.IsDefined(kind))
        {
            return DomainErrors.ValueInvalid;
        }

        var s = new ProgramSponsor
        {
            ProgramId = programId,
            SponsorSupplierId = sponsorSupplierId,
            Kind = kind,
            Status = CommitmentStatus.Active,
            SponsorshipId = sponsorshipId,
        };
        Result set = s.Set(monthlyAmount, startMonth, endMonth, isEarmarked, notes);
        return set.IsFailure ? set.Error : s;
    }

    public Result Amend(decimal monthlyAmount, DateOnly startMonth, DateOnly? endMonth, bool isEarmarked, string? notes)
    {
        if (Status == CommitmentStatus.Ended)
        {
            return ProgramErrors.CommitmentInvalidTransition;
        }

        Result set = Set(monthlyAmount, startMonth, endMonth, isEarmarked, notes);
        if (set.IsSuccess)
        {
            Touch();
        }

        return set;
    }

    public Result Pause()
    {
        if (Status != CommitmentStatus.Active)
        {
            return ProgramErrors.CommitmentInvalidTransition;
        }

        Status = CommitmentStatus.Paused;
        Touch();
        return Result.Success();
    }

    public Result Resume()
    {
        if (Status != CommitmentStatus.Paused)
        {
            return ProgramErrors.CommitmentInvalidTransition;
        }

        Status = CommitmentStatus.Active;
        Touch();
        return Result.Success();
    }

    public Result End(DateOnly lastMonth)
    {
        if (Status == CommitmentStatus.Ended)
        {
            return ProgramErrors.CommitmentInvalidTransition;
        }

        DateOnly last = MonthOf(lastMonth);
        EndMonth = last < StartMonth ? StartMonth : last;
        Status = CommitmentStatus.Ended;
        Touch();
        return Result.Success();
    }

    /// <summary>Keeps a linked commitment equal to its sponsorship (SE-1: the sponsorship stays the source of truth).</summary>
    public void FollowSponsorship(decimal monthlyAmount, DateOnly startMonth, DateOnly? endMonth, CommitmentStatus status)
    {
        if (monthlyAmount > 0)
        {
            MonthlyAmount = monthlyAmount;
        }

        StartMonth = MonthOf(startMonth);

        // A sponsorship cancelled before its first month ends the month before it starts; the commitment keeps its
        // start month (CK_ProgramSponsors_Months) - it is Ended either way.
        EndMonth = endMonth is DateOnly e ? (MonthOf(e) < StartMonth ? StartMonth : MonthOf(e)) : null;
        Status = status;
        Touch();
    }

    /// <summary>Owner answer 2: the exit of a beneficiary may lower what this sponsor owes.</summary>
    public Result Reduce(decimal by)
    {
        if (by <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        MonthlyAmount = Math.Max(0.01m, decimal.Round(MonthlyAmount - by, 2));
        Touch();
        return Result.Success();
    }

    private Result Set(decimal monthlyAmount, DateOnly startMonth, DateOnly? endMonth, bool isEarmarked, string? notes)
    {
        if (monthlyAmount <= 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        DateOnly start = MonthOf(startMonth);
        DateOnly? end = endMonth is DateOnly e ? MonthOf(e) : null;
        if (end is DateOnly last && last < start)
        {
            return ProgramErrors.DatesInvalid;
        }

        MonthlyAmount = decimal.Round(monthlyAmount, 2);
        StartMonth = start;
        EndMonth = end;
        IsEarmarked = isEarmarked;
        Notes = SupportProgram.Trim(notes, SupportProgram.TextMax);
        return Result.Success();
    }

    public static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);
}

/// <summary>SE-1: a family (or one person of it) in a program. Waiting → Active ↔ Paused → Exited. The co-sponsor shares
/// are <see cref="EnrollmentShare"/> rows; what they don't cover is covered by the program's pool.</summary>
internal sealed class ProgramEnrollment : Entity, IAuditable
{
    private ProgramEnrollment()
    {
    }

    public Guid ProgramId { get; private set; }
    public Guid FamilyId { get; private set; }
    public Guid? BeneficiaryId { get; private set; }
    public Guid? NeedLineId { get; private set; }
    public EnrollmentStatus Status { get; private set; }
    public DateOnly? JoinedOn { get; private set; }
    public DateOnly? WaitingSince { get; private set; }
    public DateOnly? ExitedOn { get; private set; }
    public string? ExitReason { get; private set; }
    public ExitSettlement? ExitSettlement { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public string? Notes { get; private set; }

    public bool IsLive => Status != EnrollmentStatus.Exited;

    public static Result<ProgramEnrollment> Create(
        Guid programId, Guid familyId, Guid? beneficiaryId, Guid? needLineId, bool waiting, DateOnly today, Guid? sponsorshipId,
        string? notes)
    {
        if (programId == Guid.Empty || familyId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        return new ProgramEnrollment
        {
            ProgramId = programId,
            FamilyId = familyId,
            BeneficiaryId = beneficiaryId,
            NeedLineId = needLineId,
            Status = waiting ? EnrollmentStatus.Waiting : EnrollmentStatus.Active,
            WaitingSince = waiting ? today : null,
            JoinedOn = waiting ? null : today,
            SponsorshipId = sponsorshipId,
            Notes = SupportProgram.Trim(notes, SupportProgram.TextMax),
        };
    }

    public Result Activate(DateOnly today)
    {
        if (Status != EnrollmentStatus.Waiting)
        {
            return ProgramErrors.EnrollmentInvalidTransition;
        }

        Status = EnrollmentStatus.Active;
        JoinedOn = today;
        Touch();
        return Result.Success();
    }

    public Result Pause()
    {
        if (Status != EnrollmentStatus.Active)
        {
            return ProgramErrors.EnrollmentInvalidTransition;
        }

        Status = EnrollmentStatus.Paused;
        Touch();
        return Result.Success();
    }

    public Result Resume()
    {
        if (Status != EnrollmentStatus.Paused)
        {
            return ProgramErrors.EnrollmentInvalidTransition;
        }

        Status = EnrollmentStatus.Active;
        Touch();
        return Result.Success();
    }

    public Result Exit(DateOnly today, string reason, ExitSettlement settlement)
    {
        if (Status == EnrollmentStatus.Exited)
        {
            return ProgramErrors.EnrollmentInvalidTransition;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        if (!Enum.IsDefined(settlement))
        {
            return DomainErrors.ValueInvalid;
        }

        Status = EnrollmentStatus.Exited;
        ExitedOn = today;
        ExitReason = SupportProgram.Trim(reason, 500);
        ExitSettlement = settlement;
        Touch();
        return Result.Success();
    }

    /// <summary>Keeps a linked enrollment equal to its sponsorship's state.</summary>
    public void FollowSponsorship(EnrollmentStatus status, DateOnly today, Guid? beneficiaryId)
    {
        BeneficiaryId = beneficiaryId;
        if (status == Status)
        {
            Touch();
            return;
        }

        Status = status;
        if (status == EnrollmentStatus.Exited)
        {
            ExitedOn = today;
            ExitReason ??= "انتهت الكفالة المرتبطة";
            ExitSettlement ??= Programs.ExitSettlement.ToPool;
        }

        Touch();
    }

    public void MoveToFamily(Guid familyId)
    {
        FamilyId = familyId;
        Touch();
    }
}

/// <summary>SE-1 (co-sponsorship in v1): a commitment's share of one enrollment, in percent. A change deactivates the old
/// rows and adds new ones (BR-007). Σ active shares ≤ 100; the rest is covered by the pool.</summary>
internal sealed class EnrollmentShare : Entity, IAuditable
{
    private EnrollmentShare()
    {
    }

    public Guid EnrollmentId { get; private set; }
    public Guid ProgramSponsorId { get; private set; }
    public decimal Percent { get; private set; }

    public static Result<EnrollmentShare> Create(Guid enrollmentId, Guid programSponsorId, decimal percent)
    {
        if (enrollmentId == Guid.Empty || programSponsorId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (percent is <= 0 or > 100)
        {
            return DomainErrors.ValueOutOfRange;
        }

        return new EnrollmentShare { EnrollmentId = enrollmentId, ProgramSponsorId = programSponsorId, Percent = decimal.Round(percent, 2) };
    }

    public void Retire() => SetActive(false);
}

/// <summary>SE-1: the program history. Insert-only (the migration adds the triggers and the REVOKE).</summary>
internal sealed class ProgramEvent
{
    public const int NoteMax = 500;

    private ProgramEvent()
    {
    }

    public Guid Id { get; private set; }
    public Guid ProgramId { get; private set; }
    public ProgramEventKind Kind { get; private set; }
    public Guid? SubjectId { get; private set; }
    public string? Note { get; private set; }
    public Guid? ByEmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static ProgramEvent Record(Guid programId, ProgramEventKind kind, Guid? subjectId, string? note, Guid? by, DateTime atUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ProgramId = programId,
            Kind = kind,
            SubjectId = subjectId,
            Note = SupportProgram.Trim(note, NoteMax),
            ByEmployeeId = by,
            AtUtc = atUtc,
        };
}
