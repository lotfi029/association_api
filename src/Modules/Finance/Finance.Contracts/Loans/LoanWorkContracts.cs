using BuildingBlocks.Messaging;

namespace Finance.Contracts.Loans;

// ---------------- R2-FIX-1 (A-3): «التحصيلات» ----------------

/// <summary>
/// One loan collection (an Income with a LoanId), as the sheet's «التحصيلات» register lists it. <see cref="InstallmentNo"/>
/// is the first installment its LIVE allocations cover (null when it has none - pending, rejected, cancelled, reversed);
/// <see cref="ScheduledInstallment"/> the loan's installment; <see cref="Check"/> <c>Ok</c> or <c>AmountDiffers</c> - the
/// preview's codes (R2-FIX-2 F-5); <c>AmountDiffers</c> = saved with «المبلغ يختلف عن القسط»; <see cref="Status"/> the document
/// status (Draft / PendingApproval / Approved / Rejected / Cancelled); <see cref="Reversed"/> when an approved reversal undid it.
/// </summary>
public sealed record LoanCollectionRow(
    Guid TransactionId, string Number, DateOnly Date, Guid LoanId, string LoanNumber, Guid BorrowerId, string BorrowerName, string NationalId,
    Guid VillageId, string VillageNameAr, int? InstallmentNo, decimal Amount, decimal ScheduledInstallment, string Check, string Status,
    bool NeedsReview, bool Reversed);

public sealed record LoanCollectionPage(IReadOnlyList<LoanCollectionRow> Items, int TotalCount, int Page, int PageSize);

/// <summary>Filters, all optional: the document date range (inclusive), the document <see cref="Status"/> by name,
/// <see cref="NeedsReview"/>, the borrower's center / village, and a search over the borrower's name and national ID, the
/// loan number and the document number. Newest first; <see cref="Page"/> is 1-based, <see cref="PageSize"/> 1–200.</summary>
public sealed record GetLoanCollectionsQuery(
    DateOnly? From, DateOnly? To, string? Status, bool? NeedsReview, Guid? CenterId, Guid? VillageId, string? Search, int Page, int PageSize)
    : IQuery<LoanCollectionPage>;
