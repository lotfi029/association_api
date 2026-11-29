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

/// <summary>SE-2: a support entry («بند دعم») - what one enrollment receives and how often. Cash: <see cref="Amount"/>;
/// Goods: <see cref="ProgramItemId"/> + <see cref="Quantity"/> (in the item's stock unit). <see cref="NextDue"/> = the first
/// occurrence on or after today (null when none is left).</summary>
public sealed record SupportEntryDto(
    Guid Id, Guid EnrollmentId, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr,
    Guid? NeedLineId, string? NeedNumber, string? NeedCategoryNameAr, string Kind, decimal? Amount, Guid? ProgramItemId, Guid? ItemId,
    string? ItemNameAr, decimal? Quantity, DateOnly StartDate, DateOnly? EndDate, string Frequency, string Status, DateOnly? NextDue,
    string? Notes);

public sealed record GetSupportEntriesQuery(Guid ProgramId, Guid? EnrollmentId, string? Status) : IQuery<IReadOnlyList<SupportEntryDto>>;

/// <summary><see cref="Kind"/>: <c>Cash</c> or <c>Goods</c>; <see cref="Frequency"/>: <c>OneTime</c>, <c>Daily</c>,
/// <c>Weekly</c>, <c>Monthly</c>, <c>Yearly</c> (a one-time entry has no end date).</summary>
public sealed record AddSupportEntryCommand(
    Guid ProgramId, Guid EnrollmentId, Guid? NeedLineId, string Kind, decimal? Amount, Guid? ProgramItemId, decimal? Quantity,
    DateOnly StartDate, DateOnly? EndDate, string Frequency, string? Notes) : ICommand<Guid>;

/// <summary>The kind and the enrollment don't change; everything else does (not once ended).</summary>
public sealed record UpdateSupportEntryCommand(
    Guid ProgramId, Guid Id, Guid? NeedLineId, decimal? Amount, Guid? ProgramItemId, decimal? Quantity, DateOnly StartDate,
    DateOnly? EndDate, string Frequency, string? Notes) : ICommand;

/// <summary><see cref="Action"/>: <c>pause</c>, <c>resume</c> or <c>end</c>.</summary>
public sealed record SupportEntryActionCommand(Guid ProgramId, Guid Id, string Action) : ICommand;

/// <summary>SE-2: one due occurrence. <see cref="ListedFrom"/> = the due date minus the program's lead time; a row is
/// <see cref="IsListed"/> once that day has come. <see cref="UnitValue"/> = the program's price for the item, else the item's
/// stock value. <see cref="Available"/> / <see cref="Shortage"/> run down the list in its order (priority, then urgent, then
/// date): what is left for this row after the rows above it, and what it still lacks.</summary>
public sealed record DueRow(
    Guid EntryId, DateOnly DueDate, DateOnly ListedFrom, bool IsListed, bool IsOverdue, Guid EnrollmentId, Guid FamilyId,
    string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid? NeedLineId, string? NeedNumber,
    string? NeedCategoryNameAr, bool IsUrgent, Guid? PriorityId, string? PriorityNameAr, int? PriorityRank, string? PriorityColorToken,
    string Kind, string Frequency, decimal? Amount, Guid? ProgramItemId, Guid? ItemId, string? ItemNameAr, Guid? WarehouseId,
    string? WarehouseNameAr, decimal? Quantity, decimal? UnitValue, decimal Value, decimal Available, decimal Shortage);

/// <summary>Per goods (item, warehouse): what the rows need, what the warehouse holds (balance − draft issues) and the gap.</summary>
public sealed record DueGoodsTotal(
    Guid ItemId, string ItemNameAr, Guid WarehouseId, string WarehouseNameAr, decimal Required, decimal Available, decimal Shortage,
    decimal Value);

/// <summary>SE-2: the due list over a date range (≤ 366 days). Cash available = the program fund's active accounts' balance
/// minus their pending outflows.</summary>
public sealed record ProgramDueList(
    Guid ProgramId, DateOnly From, DateOnly To, DateOnly Today, int LeadTimeDays, decimal CashRequired, decimal CashAvailable,
    decimal CashShortage, decimal GoodsValue, IReadOnlyList<DueGoodsTotal> Goods, IReadOnlyList<DueRow> Rows);

/// <summary><see cref="ListedOnly"/>: only rows whose listing day has come (due within the lead time, or overdue).</summary>
public sealed record GetProgramDueQuery(Guid ProgramId, DateOnly From, DateOnly To, bool ListedOnly) : IQuery<ProgramDueList>;

/// <summary>SE-2: an open need line an entry can be tied to (the entry form's picker).</summary>
public sealed record ProgramNeedLineOption(Guid Id, string NeedNumber, string? CategoryNameAr, Guid? BeneficiaryId, string Status, bool IsUrgent);

/// <summary>SE-2: the enrolled family's open need lines (Health applied - sensitive lines only with Members.Health).</summary>
public sealed record GetEnrollmentNeedLinesQuery(Guid ProgramId, Guid EnrollmentId) : IQuery<IReadOnlyList<ProgramNeedLineOption>>;
