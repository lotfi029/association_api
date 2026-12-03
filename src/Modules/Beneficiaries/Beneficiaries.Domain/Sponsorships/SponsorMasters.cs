using Beneficiaries.Domain.Errors;
using SharedKernel;

namespace Beneficiaries.Domain.Sponsorships;

/// <summary>SPN: a period a repeating need or a fixed amount comes back every (every <see cref="Every"/>
/// <see cref="Unit"/>s). Seeded: weekly, monthly (the default), quarterly, half-yearly, yearly.</summary>
internal sealed class DurationType : Entity, IAuditable
{
    public static readonly Guid MonthlyId = new("01930000-0000-7000-8000-000000000002");

    private DurationType()
    {
    }

    public string NameAr { get; private set; } = null!;
    public DurationUnit Unit { get; private set; }
    public int Every { get; private set; }
    public int SortOrder { get; private set; }

    public static Result<DurationType> Create(string nameAr, DurationUnit unit, int every, int sortOrder)
    {
        Result check = Check(nameAr, unit, every);
        return check.IsFailure ? check.Error : new DurationType { NameAr = nameAr.Trim(), Unit = unit, Every = every, SortOrder = sortOrder };
    }

    public Result Update(string nameAr, DurationUnit unit, int every, int sortOrder, bool isActive)
    {
        Result check = Check(nameAr, unit, every);
        if (check.IsFailure)
        {
            return check;
        }

        NameAr = nameAr.Trim();
        Unit = unit;
        Every = every;
        SortOrder = sortOrder;
        SetActive(isActive);
        return Result.Success();
    }

    private static Result Check(string nameAr, DurationUnit unit, int every)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        return !Enum.IsDefined(unit) || every is < 1 or > 366 ? DomainErrors.ValueOutOfRange : Result.Success();
    }
}

/// <summary>SPN: the engine's one settings row (fixed id). Grace days decide «متأخر»; a need whose period cost is at most
/// the approval limit is approved when it is submitted (0 = every need waits for an approver).</summary>
internal sealed class SponsorEngineSettings : IAuditable
{
    public static readonly Guid RowId = new("01930000-0000-7000-8000-0000000000aa");

    private SponsorEngineSettings()
    {
    }

    public Guid Id { get; private set; }
    public int MonthSwitchDay { get; private set; }
    public int GraceDays { get; private set; }
    public decimal ApprovalLimit { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }

    public static SponsorEngineSettings Default() =>
        new() { Id = RowId, MonthSwitchDay = 20, GraceDays = 0, ApprovalLimit = 0 };

    public Result Update(int monthSwitchDay, int graceDays, decimal approvalLimit, DateTime nowUtc)
    {
        if (monthSwitchDay is < 1 or > 28 || graceDays is < 0 or > 60 || approvalLimit is < 0 or > 10_000_000)
        {
            return DomainErrors.ValueOutOfRange;
        }

        MonthSwitchDay = monthSwitchDay;
        GraceDays = graceDays;
        ApprovalLimit = approvalLimit;
        UpdatedAtUtc = nowUtc;
        return Result.Success();
    }
}

/// <summary>SPN: «سجل» - one row per change on a need, sponsorship, assignment, payment or order, for the timelines.
/// Insert-only (trigger + REVOKE), never updated.</summary>
internal sealed class SpnEvent
{
    private SpnEvent()
    {
    }

    public Guid Id { get; private set; }
    public SpnSubject Subject { get; private set; }
    public Guid SubjectId { get; private set; }
    public Guid? SponsorshipId { get; private set; }
    public Guid? FamilyId { get; private set; }

    /// <summary>SPN-R: the sponsor a sponsor need is for.</summary>
    public Guid? RecipientSupplierId { get; private set; }
    public string Kind { get; private set; } = null!;
    public string? NoteAr { get; private set; }
    public Guid? EmployeeId { get; private set; }
    public DateTime AtUtc { get; private set; }

    public static SpnEvent Record(
        SpnSubject subject, Guid subjectId, Guid? sponsorshipId, Guid? familyId, string kind, string? noteAr, Guid? employeeId,
        DateTime atUtc, Guid? recipientSupplierId = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Subject = subject,
            SubjectId = subjectId,
            SponsorshipId = sponsorshipId,
            FamilyId = familyId,
            RecipientSupplierId = recipientSupplierId,
            Kind = kind,
            NoteAr = noteAr is { Length: > 500 } ? noteAr[..500] : noteAr,
            EmployeeId = employeeId,
            AtUtc = atUtc,
        };
}
