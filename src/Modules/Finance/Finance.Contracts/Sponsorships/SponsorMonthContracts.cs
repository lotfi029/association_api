using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsorships;

/// <summary>
/// SPM (plan §2, §4.1): the «لوحة الكفالات» header and KPIs for one month. <see cref="Kind"/> is <c>Current</c>, <c>Stay</c>,
/// <c>Next</c> (plan §2) or <c>Manual</c> (a month asked by the user; <see cref="DefaultMonth"/>/<see cref="DefaultReasonAr"/>
/// then say where «العودة إلى» goes). <see cref="Paid"/> is Σ per sponsor min(paid, required) (M5); <see cref="Available"/>
/// = <see cref="Paid"/> + <see cref="Balances"/> (Σ positive sponsor balances). Households are counted org-wide and follow the
/// Health rule (S8); money is fund-scoped. <see cref="LegacyActive"/> counts the installment-model sponsorships the month
/// does not include (S2).
/// </summary>
public sealed record SponsorMonthDashboard(
    DateOnly Month, string MonthAr, string Kind, string ReasonAr, DateOnly DefaultMonth, string DefaultMonthAr, string DefaultReasonAr,
    int SwitchDay, decimal Required, decimal Paid, decimal Balances, decimal Available, decimal Remaining, decimal PendingPayments,
    decimal Percent, int Sponsors, int HouseholdsWithSponsors, int HouseholdsWithoutSponsor, int WaitingLines, int LegacyActive,
    decimal Arrears = 0m, int SponsorsWithArrears = 0);

/// <summary>
/// SPM (UI spec §3): one sponsor in his month - his own shown month (plan §2) unless a month was asked. <see cref="Status"/>
/// is None/Paid/Partial/Late/Unpaid («لا مطلوب»/«مدفوع»/«جزئي»/«لم يدفع · متأخر»/«لم يدفع بعد»).
/// <see cref="PendingCredits"/> is the part of the month waiting for its payment's approval («قيد الاعتماد»);
/// <see cref="Available"/> what the month can still take (M3: required − counted − pending). <see cref="PaidMonthAr"/> is the
/// completed current month when <see cref="MonthKind"/> is <c>Next</c> («دفع نوفمبر كاملًا»).
/// </summary>
public sealed record SponsorMonthRow(
    Guid SupplierId, string NameAr, string SupplierType, string? Phone, bool IsActive, DateOnly Month, string MonthAr, string MonthKind,
    string ReasonAr, string? PaidMonthAr, decimal Required, int Households, decimal Paid, decimal PendingCredits, decimal Remaining,
    decimal Available, decimal Balance, decimal PendingPayments, DateOnly? LastPaymentDate, string Status, string StatusAr, decimal Percent,
    int GraceDays, int Sponsorships, int LegacySponsorships, decimal Arrears = 0m);

/// <summary>One household a sponsor covers in the month (UI spec §4). <see cref="NeedCategoryNameAr"/>/<see cref="NeedAmount"/>
/// are null for «بدون بند» (or a need line the caller may not see - Health).</summary>
public sealed record SponsorMonthHousehold(
    Guid SponsorshipId, string Number, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId,
    string? BeneficiaryNameAr, Guid? NeedLineId, string? NeedCategoryNameAr, decimal? NeedAmount, decimal MonthlyAmount, string Status);

/// <summary>A month credit. <see cref="Source"/> Payment/Balance/Opening; <see cref="State"/> Counted/Pending/Void (D-3, M3).</summary>
public sealed record SponsorMonthCreditItem(
    Guid Id, DateOnly Month, decimal Amount, string Source, string State, Guid? TransactionId, string? TransactionNumber, DateOnly Date,
    DateTime CreatedAtUtc);

public sealed record SponsorMonthDetail(
    SponsorMonthRow Sponsor, IReadOnlyList<SponsorMonthHousehold> Households, IReadOnlyList<SponsorMonthCreditItem> Credits);

/// <summary>«الأشهر السابقة»: one past month of a sponsor (newest first).</summary>
public sealed record SponsorPastMonth(DateOnly Month, string MonthAr, decimal Required, decimal Paid, decimal Remaining, string Status, string StatusAr);

/// <summary>«حركة الرصيد»: a payment (<see cref="Kind"/> Payment; <see cref="State"/> Approved/Pending/Reversed/Rejected/
/// Cancelled) or a credit (Credit; Counted/Pending/Void/Cancelled). <see cref="BalanceAfter"/> is the balance after this
/// line in date order (only counted lines move it). <see cref="CanCancel"/>: a live credit may be cancelled.</summary>
public sealed record SponsorLedgerLine(
    string Kind, Guid Id, DateOnly Date, DateTime AtUtc, string? Number, decimal Amount, string State, DateOnly? Month, string? Source,
    decimal BalanceAfter, bool CanCancel);

/// <summary>«احتياجات بانتظار كافل» (UI spec §6): a Waiting sponsorship need line with this month's coverage.</summary>
public sealed record WaitingSponsorshipNeed(
    Guid LineId, Guid FamilyId, string FamilyNumber, string FamilyNameAr, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid CategoryId,
    string CategoryNameAr, decimal NeedAmount, decimal Covered, decimal Uncovered, string Priority, int WaitingDays, DateOnly Since);

public sealed record GetSponsorMonthDashboardQuery(DateOnly? Month, Guid? FundId, DateOnly? Today = null) : IQuery<SponsorMonthDashboard>;

/// <summary><see cref="Status"/>: Paid / Partial / Unpaid (Late and Unpaid); <see cref="Sort"/>: remaining (default) /
/// required / name. 1-based page.</summary>
public sealed record GetSponsorMonthRowsQuery(
    DateOnly? Month, Guid? FundId, string? Search, string? Status, string? Sort, int Page, int PageSize, DateOnly? Today = null)
    : IQuery<(IReadOnlyList<SponsorMonthRow> Items, int Total)>;

public sealed record GetSponsorMonthQuery(Guid SupplierId, DateOnly? Month, DateOnly? Today = null) : IQuery<SponsorMonthDetail>;

public sealed record GetSponsorPastMonthsQuery(Guid SupplierId, int Take, DateOnly? Today = null) : IQuery<IReadOnlyList<SponsorPastMonth>>;

public sealed record GetSponsorLedgerQuery(Guid SupplierId, int Page, int PageSize) : IQuery<(IReadOnlyList<SponsorLedgerLine> Items, int Total)>;

/// <summary>F1: one sponsor's row of <c>GET /api/finance/sponsors</c> (same shape and money redaction).</summary>
public sealed record GetSponsorQuery(Guid SupplierId) : IQuery<SponsorListItem>;

public sealed record GetWaitingSponsorshipNeedsQuery(int Page, int PageSize) : IQuery<(IReadOnlyList<WaitingSponsorshipNeed> Items, int Total)>;

/// <summary>
/// SPM «تسجيل دفعة» (plan §3.3): ONE income from the sponsor (PendingApproval, the existing workflow) + 0-1 month credit of
/// <see cref="MonthAmount"/> for <see cref="Month"/> (≤ the payment, ≤ the month's available - M3). The rest is the sponsor's
/// balance once approved.
/// </summary>
public sealed record RecordSponsorPaymentCommand(
    Guid SupplierId, decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes,
    DateOnly? Month, decimal MonthAmount) : ICommand<SponsorPaymentResult>;

public sealed record SponsorPaymentResult(Guid TransactionId, string Number, Guid? CreditId);

/// <summary>«خصم من الرصيد»: a Balance credit (≤ the balance, ≤ the month's available). <see cref="FundId"/> defaults to the
/// fund of the sponsor's latest counted payment.</summary>
public sealed record ApplySponsorBalanceCommand(Guid SupplierId, DateOnly Month, decimal Amount, Guid? FundId) : ICommand<Guid>;

/// <summary>«إلغاء الحساب»: the credit returns to the balance.</summary>
public sealed record CancelSponsorCreditCommand(Guid Id) : ICommand;

/// <summary>
/// SPM (plan §3, §4.3): a Monthly sponsorship, Active at once. <see cref="NeedLineId"/> (optional) is a «بند كفالة» of the
/// household; with <see cref="MarkNeedSponsored"/> the line becomes «مكفول» (the ONLY automatic status change, by the user's
/// checkbox - R5). <see cref="FundId"/> defaults to the General fund, <see cref="CategoryId"/> to «كفالات».
/// </summary>
public sealed record CreateMonthlySponsorshipCommand(
    Guid SponsorSupplierId, Guid FamilyId, Guid? BeneficiaryId, Guid? FundId, Guid? CategoryId, decimal MonthlyAmount, DateOnly StartMonth,
    DateOnly? EndMonth, Guid? NeedLineId, bool MarkNeedSponsored, string? Notes) : ICommand<CreatedSponsorship>;

public sealed record CreatedSponsorship(Guid Id, string Number);

/// <summary>SPM (plan §3.2 step 2): a household's «بنود كفالة» for the wizard, with this month's coverage - Finance-gated
/// (Finance.Sponsorships.View), so an accountant without Beneficiaries.View can pick a line. Health rule as everywhere (M6).</summary>
public sealed record FamilySponsorshipLine(
    Guid LineId, Guid? BeneficiaryId, string? BeneficiaryNameAr, Guid CategoryId, string CategoryNameAr, decimal NeedAmount, decimal Covered,
    decimal Uncovered, string Status, string Priority, DateOnly Since);

public sealed record GetFamilySponsorshipLinesQuery(Guid FamilyId) : IQuery<IReadOnlyList<FamilySponsorshipLine>>;

/// <summary>SPM (UI spec §5 wizard step 1): Waiting sponsorship lines per household («n بانتظار كافل»).</summary>
public sealed record GetSponsorshipWaitingCountsQuery(IReadOnlyList<Guid> FamilyIds) : IQuery<IReadOnlyDictionary<Guid, int>>;

/// <summary>RVF (H2): what reversing a sponsor payment would do - the «خصم من الرصيد» credits its approval cancels (newest month
/// first) so the sponsor's balance never goes below zero. Empty for any other document, or when the balance stays covered.</summary>
public sealed record GetSponsorReversalImpactQuery(Guid TransactionId) : IQuery<SponsorReversalImpact>;

public sealed record SponsorReversalImpact(bool IsSponsorPayment, IReadOnlyList<SponsorReversalCredit> CreditsToCancel);

public sealed record SponsorReversalCredit(Guid CreditId, DateOnly Month, string MonthAr, decimal Amount);
