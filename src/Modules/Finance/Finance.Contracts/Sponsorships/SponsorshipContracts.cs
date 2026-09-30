using BuildingBlocks.Messaging;

namespace Finance.Contracts.Sponsorships;

/// <summary>FR-34, the same numbers everywhere (one calculator). <see cref="Credit"/> is «رصيد دائن» (O4/R7);
/// <see cref="CollectionRate"/> is Received ÷ DueToDate, a percentage.</summary>
public sealed record SponsorshipTotals(
    decimal Expected, decimal DueToDate, decimal Received, decimal Pending, decimal Remaining, decimal Overdue, int OverdueCount,
    decimal Credit, decimal CollectionRate);

/// <summary><see cref="State"/> Open/Suspended/Cancelled/Waived (stored); <see cref="PaymentStatus"/> Paid/PartiallyPaid/Unpaid
/// or the stored state (derived).</summary>
public sealed record InstallmentItem(
    Guid Id, int SeqNo, DateOnly PeriodStart, DateOnly PeriodEnd, DateOnly DueDate, decimal ExpectedAmount, decimal PaidAmount,
    string State, string PaymentStatus, bool IsOverdue);

/// <summary>A payment (an income with this sponsorship) and how its money was allocated.</summary>
public sealed record SponsorshipPaymentItem(
    Guid TransactionId, string Number, DateOnly Date, decimal Amount, string Status, Guid? ReversedByTransactionId,
    decimal AllocatedToInstallments, decimal Credit);

public sealed record SponsorshipSummary(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid BeneficiaryId, string BeneficiaryNameAr, Guid FundId,
    decimal Amount, string Preset, string IntervalUnit, int IntervalCount, DateOnly StartDate, DateOnly EndDate, string Status,
    SponsorshipTotals Totals);

public sealed record SponsorshipDetail(
    Guid Id, string Number, Guid SponsorSupplierId, string SponsorNameAr, Guid BeneficiaryId, string BeneficiaryNameAr,
    Guid FundId, string FundNameAr, Guid CategoryId, string CategoryNameAr, decimal Amount, string Preset, string IntervalUnit, int IntervalCount,
    DateOnly StartDate, DateOnly EndDate, string Status, string? Purpose, string? Notes, DateOnly? SuspendedFrom, string? CancelReason,
    string? CompleteReason, int GraceDays, string OverpaymentPolicy, SponsorshipTotals Totals,
    IReadOnlyList<InstallmentItem> Installments, IReadOnlyList<SponsorshipPaymentItem> Payments);

/// <summary>CSV-1 (A-2). The list's figures over the whole filter, not the page: <see cref="Count"/> sponsorships, the
/// <see cref="Active"/> ones, the sums of each row's <see cref="SponsorshipTotals"/> (one calculator,
/// <c>SponsorshipTotalsCalculator</c>), and <see cref="OverdueCount"/> - the sponsorships with at least one overdue
/// installment (the web tile «N كفالة متأخرة»), not the installments.</summary>
public sealed record SponsorshipListTotals(int Count, int Active, decimal Received, decimal Remaining, decimal Overdue, int OverdueCount);

/// <summary>CSV-1: <see cref="Totals"/> is appended last (additive).</summary>
public sealed record SponsorshipPage(IReadOnlyList<SponsorshipSummary> Items, int TotalCount, int Page, int PageSize, SponsorshipListTotals Totals);

public sealed record GetSponsorshipsQuery(string? Status, Guid? SponsorId, Guid? BeneficiaryId, bool OverdueOnly, int Page, int PageSize)
    : IQuery<SponsorshipPage>;

public sealed record GetSponsorshipQuery(Guid Id) : IQuery<SponsorshipDetail>;

/// <summary><see cref="Preset"/> Weekly / Monthly / Quarterly / SemiAnnual / Yearly / Custom; <see cref="IntervalUnit"/>
/// (Day/Week/Month/Year) and <see cref="IntervalCount"/> (1-366) are read for Custom only. <see cref="FundId"/> defaults to the
/// General fund, <see cref="CategoryId"/> to «كفالات».</summary>
public sealed record CreateSponsorshipCommand(
    Guid SponsorSupplierId, Guid BeneficiaryId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly EndDate, string? Purpose, string? Notes) : ICommand<Guid>;

public sealed record UpdateSponsorshipCommand(
    Guid Id, Guid SponsorSupplierId, Guid BeneficiaryId, Guid? FundId, Guid? CategoryId, decimal Amount, string Preset, string? IntervalUnit,
    int? IntervalCount, DateOnly StartDate, DateOnly EndDate, string? Purpose, string? Notes) : ICommand;

public sealed record ActivateSponsorshipCommand(Guid Id) : ICommand;

/// <summary>A new amount from <see cref="EffectiveDate"/> (unpaid, unstarted installments only) and optionally a new end date.</summary>
public sealed record AmendSponsorshipCommand(Guid Id, decimal Amount, DateOnly EffectiveDate, DateOnly? EndDate) : ICommand;

public sealed record SuspendSponsorshipCommand(Guid Id, DateOnly FromDate) : ICommand;

public sealed record ResumeSponsorshipCommand(Guid Id) : ICommand;

public sealed record CancelSponsorshipCommand(Guid Id, string Reason) : ICommand;

/// <summary><see cref="WaiveRemaining"/> must be true when installments are unpaid or credit remains (R7 default).</summary>
public sealed record CompleteSponsorshipCommand(Guid Id, string Reason, bool WaiveRemaining) : ICommand;

/// <summary>Records a payment: an Income (PendingApproval) of the sponsorship's fund and category, allocated when approved.</summary>
public sealed record RecordSponsorshipPaymentCommand(
    Guid Id, decimal Amount, DateOnly Date, Guid AccountId, string? PaymentMethod, string? Reference, string? Notes) : ICommand<Guid>;

public sealed record GetBeneficiarySponsorshipsQuery(Guid BeneficiaryId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

public sealed record GetSponsorSponsorshipsQuery(Guid SupplierId) : IQuery<IReadOnlyList<SponsorshipSummary>>;

/// <summary>O4: the sponsor's effective settings; <see cref="IsDefault"/> when no row exists (the global defaults apply).</summary>
public sealed record SponsorSettingsItem(Guid SupplierId, int GraceDays, string OverpaymentPolicy, bool IsDefault);

public sealed record GetSponsorSettingsQuery(Guid SupplierId) : IQuery<SponsorSettingsItem>;

public sealed record SetSponsorSettingsCommand(Guid SupplierId, int GraceDays, string OverpaymentPolicy) : ICommand;
