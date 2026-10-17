using BuildingBlocks.Messaging;
using Finance.Contracts.Sponsorships;

namespace Finance.Contracts.Reports;

/// <summary>
/// BS-A9 R-S1 «ملخص الكفالات الشهري». One row per calendar month touched by the range. The installment figures are the
/// month's whole due installments: <see cref="MonthlySponsorshipRow.Required"/>, <see cref="MonthlySponsorshipRow.CollectedForMonth"/>
/// («المحصّل عن الشهر», advance included), <see cref="MonthlySponsorshipRow.Remaining"/> and
/// <see cref="MonthlySponsorshipRow.UnpaidNow"/> («غير المسدد حتى اليوم» - that month's late installments still unpaid today).
/// The money figures are by document date inside the range: <see cref="MonthlySponsorshipRow.PaidOut"/> and
/// <see cref="MonthlySponsorshipRow.CashReceived"/> («المقبوض فعليًا في الشهر»). <see cref="Note"/>: the figures are as of
/// today, not a historical snapshot (P5).
/// </summary>
public sealed record MonthlySponsorshipReport(DateRange Range, IReadOnlyList<MonthlySponsorshipRow> Rows, MonthlySponsorshipRow Total, string Note);

public sealed record MonthlySponsorshipRow(
    DateOnly? MonthStart, DateOnly? MonthEnd, decimal Required, decimal CollectedForMonth, decimal Remaining, decimal UnpaidNow, decimal PaidOut,
    decimal CashReceived);

public sealed record GetMonthlySponsorshipReportQuery(DateOnly? From, DateOnly? To, Guid? FundId) : IQuery<MonthlySponsorshipReport>;

/// <summary>BS-A9 R-S2 «المطلوب من الكفلاء»: every sponsor for <see cref="MonthStart"/>'s month, the dashboard's sponsor columns
/// plus email; <see cref="Rows"/> is paged (optional), <see cref="Total"/> covers every row.</summary>
public sealed record SponsorsDueReport(DateOnly MonthStart, DateOnly MonthEnd, IReadOnlyList<SponsorDueRow> Rows, SponsorDueRow Total);

/// <summary><c>Month</c> is <c>yyyy-MM</c> (default: the current month); <c>OnlyWithDue</c> (default true) keeps sponsors with
/// something due.</summary>
public sealed record GetSponsorsDueReportQuery(string? Month, Guid? FundId, bool OnlyWithDue = true, int? Page = null, int? PageSize = null)
    : IQuery<SponsorsDueReport>;

/// <summary>BS-A9 R-S3 «مصروفات الكفالات»: approved expenses to a sponsored beneficiary in the range, with each approved reversal
/// as a negative row on its own date. <see cref="Total"/> = the dashboard's <c>paidOutInRange</c> for the same filter.</summary>
public sealed record SponsorshipPaidOutReport(
    DateRange Range, decimal Total, IReadOnlyList<PaidOutMonthTotal> ByMonth, IReadOnlyList<PaidOutBeneficiaryTotal> ByBeneficiary,
    IReadOnlyList<SponsorshipPaidOutRow> Rows);

public sealed record SponsorshipPaidOutRow(
    Guid TransactionId, DateOnly Date, string Number, bool IsReversal, Guid BeneficiaryId, string BeneficiaryNameAr, decimal Amount,
    string? CategoryNameAr, string? AccountNameAr);

public sealed record PaidOutMonthTotal(DateOnly MonthStart, decimal Amount);

public sealed record PaidOutBeneficiaryTotal(Guid BeneficiaryId, string BeneficiaryNameAr, decimal Amount);

public sealed record GetSponsorshipPaidOutReportQuery(DateOnly? From, DateOnly? To, Guid? FundId, Guid? BeneficiaryId, int? Page = null, int? PageSize = null)
    : IQuery<SponsorshipPaidOutReport>;
