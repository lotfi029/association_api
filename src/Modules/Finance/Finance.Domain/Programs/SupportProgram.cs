using Finance.Domain.Errors;
using SharedKernel;

namespace Finance.Domain.Programs;

/// <summary>
/// SE-1 (sponsor engine) - «برنامج كفالة». A program groups the families it supports (<see cref="ProgramEnrollment"/>),
/// the sponsors who fund it (<see cref="ProgramSponsor"/>) and the goods it can give (<see cref="ProgramItem"/>), in one
/// fund chosen at creation (the sponsorship fund by default, owner answer 1). Money is pooled unless a commitment is
/// earmarked. A program is Draft → Planned → Active → Closed; it never gets deleted (BR-007).
/// </summary>
internal sealed class SupportProgram : Entity, IAuditable
{
    public const int NameMax = 200;
    public const int TextMax = 1000;
    public const int MaxLeadTimeDays = 90;
    public const int DefaultLeadTimeDays = 7;

    private SupportProgram()
    {
    }

    public string Number { get; private set; } = null!;
    public string NameAr { get; private set; } = null!;
    public string? Description { get; private set; }
    public Guid FundId { get; private set; }
    public ProgramStatus Status { get; private set; }
    public DateOnly StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public bool SupportsCash { get; private set; }
    public bool SupportsGoods { get; private set; }

    /// <summary>Owner answer: an in-kind entry may be paid as its cash equivalent when allowed.</summary>
    public bool AllowsCashSubstitution { get; private set; }

    /// <summary>Owner answer: an entry is listed as due this many days before its date (default 7).</summary>
    public int LeadTimeDays { get; private set; } = DefaultLeadTimeDays;

    public int? TargetFamilies { get; private set; }
    public decimal? MonthlyBudget { get; private set; }

    /// <summary>Eligibility (empty list = any): the family must hold one of these case types.</summary>
    public List<Guid> EligibleCaseTypeIds { get; private set; } = [];

    /// <summary>Eligibility (empty list = any): the family's priority must be one of these.</summary>
    public List<Guid> EligiblePriorityIds { get; private set; } = [];

    /// <summary>Eligibility: the family's net monthly income must not be above this.</summary>
    public decimal? MaxMonthlyIncome { get; private set; }

    /// <summary>The default program of its fund - the home of the monthly sponsorships moved in by the migration and of
    /// every new monthly sponsorship in that fund.</summary>
    public bool IsDefault { get; private set; }

    public string? Notes { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTime? ActivatedAtUtc { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public string? CloseReason { get; private set; }

    public bool IsClosed => Status == ProgramStatus.Closed;

    public static Result<SupportProgram> Create(
        string number, string nameAr, string? description, Guid fundId, DateOnly startDate, DateOnly? endDate,
        bool supportsCash, bool supportsGoods, bool allowsCashSubstitution, int leadTimeDays, int? targetFamilies,
        decimal? monthlyBudget, IEnumerable<Guid>? caseTypeIds, IEnumerable<Guid>? priorityIds, decimal? maxMonthlyIncome,
        bool isDefault, string? notes, Guid createdBy)
    {
        if (DomainErrors.Blank(number))
        {
            return DomainErrors.NumberRequired;
        }

        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        var program = new SupportProgram
        {
            Number = number,
            FundId = fundId,
            Status = ProgramStatus.Draft,
            IsDefault = isDefault,
            CreatedBy = createdBy,
        };

        Result set = program.Set(nameAr, description, startDate, endDate, supportsCash, supportsGoods, allowsCashSubstitution,
            leadTimeDays, targetFamilies, monthlyBudget, caseTypeIds, priorityIds, maxMonthlyIncome, notes);
        return set.IsFailure ? set.Error : program;
    }

    public Result Update(
        string nameAr, string? description, DateOnly startDate, DateOnly? endDate, bool supportsCash, bool supportsGoods,
        bool allowsCashSubstitution, int leadTimeDays, int? targetFamilies, decimal? monthlyBudget, IEnumerable<Guid>? caseTypeIds,
        IEnumerable<Guid>? priorityIds, decimal? maxMonthlyIncome, string? notes)
    {
        if (IsClosed)
        {
            return ProgramErrors.Closed;
        }

        Result set = Set(nameAr, description, startDate, endDate, supportsCash, supportsGoods, allowsCashSubstitution, leadTimeDays,
            targetFamilies, monthlyBudget, caseTypeIds, priorityIds, maxMonthlyIncome, notes);
        if (set.IsSuccess)
        {
            Touch();
        }

        return set;
    }

    /// <summary>Only while nothing hangs off the program (the handler checks the sponsors and enrollments).</summary>
    public Result ChangeFund(Guid fundId)
    {
        if (fundId == Guid.Empty)
        {
            return DomainErrors.IdRequired;
        }

        if (IsClosed)
        {
            return ProgramErrors.Closed;
        }

        FundId = fundId;
        Touch();
        return Result.Success();
    }

    public Result Plan()
    {
        if (Status != ProgramStatus.Draft)
        {
            return ProgramErrors.InvalidTransition;
        }

        Status = ProgramStatus.Planned;
        Touch();
        return Result.Success();
    }

    public Result Activate(DateTime nowUtc)
    {
        if (Status is not (ProgramStatus.Draft or ProgramStatus.Planned))
        {
            return ProgramErrors.InvalidTransition;
        }

        Status = ProgramStatus.Active;
        ActivatedAtUtc = nowUtc;
        Touch();
        return Result.Success();
    }

    public Result Close(string reason, DateTime nowUtc)
    {
        if (IsClosed)
        {
            return ProgramErrors.InvalidTransition;
        }

        if (DomainErrors.Blank(reason))
        {
            return DomainErrors.ValueRequired;
        }

        Status = ProgramStatus.Closed;
        ClosedAtUtc = nowUtc;
        CloseReason = Trim(reason, 500);
        Touch();
        return Result.Success();
    }

    private Result Set(
        string nameAr, string? description, DateOnly startDate, DateOnly? endDate, bool supportsCash, bool supportsGoods,
        bool allowsCashSubstitution, int leadTimeDays, int? targetFamilies, decimal? monthlyBudget, IEnumerable<Guid>? caseTypeIds,
        IEnumerable<Guid>? priorityIds, decimal? maxMonthlyIncome, string? notes)
    {
        if (DomainErrors.Blank(nameAr))
        {
            return DomainErrors.NameRequired;
        }

        if (endDate is DateOnly end && end < startDate)
        {
            return ProgramErrors.DatesInvalid;
        }

        if (!supportsCash && !supportsGoods)
        {
            return ProgramErrors.NoSupportKind;
        }

        if (leadTimeDays is < 0 or > MaxLeadTimeDays
            || targetFamilies is < 1
            || monthlyBudget is < 0
            || maxMonthlyIncome is < 0)
        {
            return DomainErrors.ValueOutOfRange;
        }

        NameAr = Trim(nameAr, NameMax)!;
        Description = Trim(description, TextMax);
        StartDate = startDate;
        EndDate = endDate;
        SupportsCash = supportsCash;
        SupportsGoods = supportsGoods;
        AllowsCashSubstitution = supportsGoods && supportsCash && allowsCashSubstitution;
        LeadTimeDays = leadTimeDays;
        TargetFamilies = targetFamilies;
        MonthlyBudget = monthlyBudget;
        EligibleCaseTypeIds = caseTypeIds?.Where(i => i != Guid.Empty).Distinct().ToList() ?? [];
        EligiblePriorityIds = priorityIds?.Where(i => i != Guid.Empty).Distinct().ToList() ?? [];
        MaxMonthlyIncome = maxMonthlyIncome;
        Notes = Trim(notes, TextMax);
        return Result.Success();
    }

    internal static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string t = value.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
