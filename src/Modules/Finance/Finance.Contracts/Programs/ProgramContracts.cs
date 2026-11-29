using BuildingBlocks.Messaging;

namespace Finance.Contracts.Programs;

/// <summary>SE-1 (sponsor engine): a program on the list. <see cref="MonthlyCommitted"/> is what its active commitments
/// pledge this month (a per-beneficiary commitment counts its share of the live enrollments).</summary>
public sealed record ProgramSummary(
    Guid Id, string Number, string NameAr, Guid FundId, string FundNameAr, string Status, DateOnly StartDate, DateOnly? EndDate,
    bool SupportsCash, bool SupportsGoods, bool IsDefault, int? TargetFamilies, decimal? MonthlyBudget,
    int ActiveEnrollments, int WaitingEnrollments, int ActiveSponsors, decimal MonthlyCommitted);

public sealed record ProgramItemDto(Guid Id, Guid ItemId, string ItemNameAr, string? ItemSku, decimal? Price, Guid WarehouseId, string WarehouseNameAr);

public sealed record ProgramDetail(
    Guid Id, string Number, string NameAr, string? Description, Guid FundId, string FundNameAr, string Status,
    DateOnly StartDate, DateOnly? EndDate, bool SupportsCash, bool SupportsGoods, bool AllowsCashSubstitution, int LeadTimeDays,
    int? TargetFamilies, decimal? MonthlyBudget, IReadOnlyList<Guid> EligibleCaseTypeIds, IReadOnlyList<Guid> EligiblePriorityIds,
    decimal? MaxMonthlyIncome, bool IsDefault, string? Notes, DateTime CreatedAtUtc, DateTime? ActivatedAtUtc, DateTime? ClosedAtUtc,
    string? CloseReason, bool FundLocked, IReadOnlyList<ProgramItemDto> Items,
    int ActiveEnrollments, int WaitingEnrollments, int ActiveSponsors, decimal MonthlyCommitted);

/// <summary>A commitment. <see cref="RequiredThisMonth"/>: Fixed = the monthly amount; PerBeneficiary = the amount × the
/// sum of its live shares (0 when paused, ended or outside its months).</summary>
public sealed record ProgramSponsorDto(
    Guid Id, Guid SponsorSupplierId, string SponsorNameAr, string Kind, decimal MonthlyAmount, DateOnly StartMonth, DateOnly? EndMonth,
    bool IsEarmarked, string Status, Guid? SponsorshipId, int SharedEnrollments, decimal RequiredThisMonth, string? Notes);

public sealed record EnrollmentShareDto(Guid ProgramSponsorId, string SponsorNameAr, decimal Percent);

/// <summary>An enrollment. <see cref="PoolPercent"/> = 100 − Σ live shares (what the program's pool covers).</summary>
public sealed record EnrollmentDto(
    Guid Id, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid? NeedLineId,
    string Status, DateOnly? JoinedOn, DateOnly? WaitingSince, DateOnly? ExitedOn, string? ExitReason, string? ExitSettlement,
    Guid? SponsorshipId, IReadOnlyList<EnrollmentShareDto> Shares, decimal PoolPercent, string? Notes);

public sealed record ProgramEventDto(Guid Id, string Kind, Guid? SubjectId, string? Note, Guid? ByEmployeeId, string? ByNameAr, DateTime AtUtc);

public sealed record ShareInput(Guid ProgramSponsorId, decimal Percent);

public sealed record GetProgramsQuery(Guid? FundId, string? Status, string? Search) : IQuery<IReadOnlyList<ProgramSummary>>;

public sealed record GetProgramQuery(Guid Id) : IQuery<ProgramDetail>;

public sealed record GetProgramSponsorsQuery(Guid ProgramId) : IQuery<IReadOnlyList<ProgramSponsorDto>>;

public sealed record GetProgramEnrollmentsQuery(Guid ProgramId, string? Status) : IQuery<IReadOnlyList<EnrollmentDto>>;

public sealed record GetProgramHistoryQuery(Guid ProgramId) : IQuery<IReadOnlyList<ProgramEventDto>>;

public sealed record CreateProgramCommand(
    string NameAr, string? Description, Guid FundId, DateOnly StartDate, DateOnly? EndDate, bool SupportsCash, bool SupportsGoods,
    bool AllowsCashSubstitution, int? LeadTimeDays, int? TargetFamilies, decimal? MonthlyBudget, IReadOnlyList<Guid>? EligibleCaseTypeIds,
    IReadOnlyList<Guid>? EligiblePriorityIds, decimal? MaxMonthlyIncome, string? Notes) : ICommand<Guid>;

public sealed record UpdateProgramCommand(
    Guid Id, string NameAr, string? Description, DateOnly StartDate, DateOnly? EndDate, bool SupportsCash, bool SupportsGoods,
    bool AllowsCashSubstitution, int? LeadTimeDays, int? TargetFamilies, decimal? MonthlyBudget, IReadOnlyList<Guid>? EligibleCaseTypeIds,
    IReadOnlyList<Guid>? EligiblePriorityIds, decimal? MaxMonthlyIncome, string? Notes) : ICommand;

public sealed record ChangeProgramFundCommand(Guid Id, Guid FundId) : ICommand;

/// <summary><see cref="Action"/>: <c>plan</c>, <c>activate</c> or <c>close</c> (a reason is required to close).</summary>
public sealed record ProgramTransitionCommand(Guid Id, string Action, string? Reason) : ICommand;

public sealed record AddProgramItemCommand(Guid ProgramId, Guid ItemId, decimal? Price, Guid WarehouseId) : ICommand<Guid>;

public sealed record UpdateProgramItemCommand(Guid ProgramId, Guid Id, decimal? Price, Guid WarehouseId) : ICommand;

public sealed record RemoveProgramItemCommand(Guid ProgramId, Guid Id) : ICommand;

public sealed record AddProgramSponsorCommand(
    Guid ProgramId, Guid SponsorSupplierId, string Kind, decimal MonthlyAmount, DateOnly StartMonth, DateOnly? EndMonth,
    bool IsEarmarked, string? Notes) : ICommand<Guid>;

public sealed record AmendProgramSponsorCommand(
    Guid ProgramId, Guid Id, decimal MonthlyAmount, DateOnly StartMonth, DateOnly? EndMonth, bool IsEarmarked, string? Notes) : ICommand;

/// <summary><see cref="Action"/>: <c>pause</c>, <c>resume</c> or <c>end</c> (<see cref="LastMonth"/> = the last month counted;
/// default the current month).</summary>
public sealed record ProgramSponsorActionCommand(Guid ProgramId, Guid Id, string Action, DateOnly? LastMonth) : ICommand;

/// <summary>Enrolls a family (or one person of it, <see cref="BeneficiaryId"/>). It goes on the waiting list when asked
/// (<see cref="Waiting"/>) or when the program has reached its target. <see cref="Shares"/> are optional co-sponsor shares.</summary>
public sealed record EnrollFamilyCommand(
    Guid ProgramId, Guid FamilyId, Guid? BeneficiaryId, Guid? NeedLineId, bool Waiting, string? Notes, IReadOnlyList<ShareInput>? Shares)
    : ICommand<Guid>;

/// <summary><see cref="Action"/>: <c>activate</c> (from the waiting list), <c>pause</c> or <c>resume</c>.</summary>
public sealed record EnrollmentActionCommand(Guid ProgramId, Guid Id, string Action) : ICommand;

/// <summary><see cref="Settlement"/>: <c>ToPool</c> (the sponsor's earmarked balance goes to the pool) or
/// <c>ReduceSponsor</c> (what the sponsors of this enrollment owe each month is reduced by its part).</summary>
public sealed record ExitEnrollmentCommand(Guid ProgramId, Guid Id, string Reason, string Settlement) : ICommand;

public sealed record SetEnrollmentSharesCommand(Guid ProgramId, Guid Id, IReadOnlyList<ShareInput> Shares) : ICommand;

/// <summary>The goods picker of a program: active stock items (ids-mode resolves inactive ones too), names only.</summary>
public sealed record ProgramItemLookupItem(Guid Id, string Sku, string NameAr, bool IsActive);

public sealed record ProgramWarehouseLookupItem(Guid Id, string Code, string NameAr, bool IsActive);

public sealed record GetProgramItemLookupQuery(string? Search, IReadOnlyList<Guid>? Ids) : IQuery<IReadOnlyList<ProgramItemLookupItem>>;

public sealed record GetProgramWarehouseLookupQuery : IQuery<IReadOnlyList<ProgramWarehouseLookupItem>>;
