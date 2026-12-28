using BuildingBlocks.Messaging;
using Finance.Contracts.Transactions;

namespace Finance.Contracts.Loans;

/// <summary>A borrower typed inline while registering a loan (SR-5.6: the person is saved once and reused).</summary>
public sealed record NewBorrowerInput(
    string FullName, string NationalId, string? Phone, Guid CenterId, Guid VillageId, Guid? FamilyId, string? Notes);

/// <summary>D-R2-4: one optional guarantor per loan.</summary>
public sealed record GuarantorInput(string Name, string? NationalId, string? Phone);

/// <summary>
/// Rev. 2 §3.1 Register. Exactly one of <see cref="BorrowerId"/> / <see cref="NewBorrower"/>. The execution date is
/// <see cref="ExecutionDateOverride"/> ?? <see cref="RegistrationDate"/> + the days-to-execution setting; the registration
/// date is not in the future, the override may be. A borrower who already holds an Active or PayoutPending loan gets a
/// concurrent loan, AwaitingApproval (D-R2-6).
/// </summary>
public sealed record RegisterLoanCommand(
    Guid? BorrowerId, NewBorrowerInput? NewBorrower, Guid ProductId, Guid ProjectId, DateOnly RegistrationDate,
    DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes) : ICommand<Guid>;

/// <summary>
/// R2-FIX-1 (I-1) «قرض قائم» (Loans.Setup): an existing loan entered once at go-live - the <see cref="RegisterLoanCommand"/>
/// fields plus <see cref="CollectedToDate"/> (0 ≤ collected &lt; NetDue) and <see cref="AsOfDate"/> (the date that figure is
/// true at: not in the future, not before the execution date). Created Active with no payout document (AwaitingApproval
/// when concurrent, D-R2-6, approved straight to Active).
/// </summary>
public sealed record RegisterOpeningLoanCommand(
    Guid? BorrowerId, NewBorrowerInput? NewBorrower, Guid ProductId, Guid ProjectId, DateOnly RegistrationDate,
    DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes, decimal CollectedToDate, DateOnly AsOfDate) : ICommand<Guid>
{
    public RegisterLoanCommand ToRegister() =>
        new(BorrowerId, NewBorrower, ProductId, ProjectId, RegistrationDate, ExecutionDateOverride, Guarantor, Notes);
}

/// <summary>R2-FIX-1 (I-1): an opening loan's figures, while no document collection or write-off touches it (409
/// <c>Loan.OpeningLocked</c>). The borrower and the product never change.</summary>
public sealed record UpdateOpeningLoanCommand(
    Guid Id, Guid ProjectId, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes,
    decimal CollectedToDate, DateOnly AsOfDate) : ICommand;

/// <summary>Draft or AwaitingApproval only. The product never changes (cancel and re-register).</summary>
public sealed record UpdateLoanCommand(
    Guid Id, Guid ProjectId, DateOnly RegistrationDate, DateOnly? ExecutionDateOverride, GuarantorInput? Guarantor, string? Notes) : ICommand;

/// <summary>«تفعيل» (Loans.Manage or Setup): an opening loan AwaitingApproval → Active; any other waiting loan → Draft.</summary>
public sealed record ApproveConcurrentLoanCommand(Guid Id) : ICommand;

/// <summary>D-R2-5: Draft, AwaitingApproval or PayoutPending → Cancelled (a waiting payout document is cancelled too).</summary>
public sealed record CancelLoanCommand(Guid Id, string Reason) : ICommand;

/// <summary>§3.3 «طلب إعفاء» (association_docs#140): writes off all that remains of the loan at once, dated today, with a
/// reason and an optional file (D-4). Needs <c>Loans.WriteOff</c> and <c>Loans.Manage</c>. Returns the write-off's id.</summary>
public sealed record WriteOffLoanCommand(Guid LoanId, string Reason, byte[]? Attachment, string? AttachmentFileName) : ICommand<Guid>;

/// <summary>Takes a write-off back at once, dated today: the loan is what it was before it.</summary>
public sealed record ReverseLoanWriteOffCommand(Guid LoanId, Guid WriteOffId, string Reason) : ICommand;

public sealed record LoanWriteOffAttachmentFile(string FileName, string ContentType, string FullPath);

public sealed record GetLoanWriteOffAttachmentQuery(Guid LoanId, Guid WriteOffId) : IQuery<LoanWriteOffAttachmentFile>;

/// <summary>§3.1 Payout: an Expense from the loan fund on any active account, posted at once - the loan is Active. association_docs#154: with
/// <see cref="AsDraft"/> the Expense waits as a Draft (nothing is posted, the balance is not checked) and the loan is
/// PayoutPending until it is posted (<see cref="PostLoanPayoutCommand"/>, or the transactions list) or discarded.</summary>
public sealed record RequestLoanPayoutCommand(Guid Id, Guid? AccountId, DateOnly? Date, string? PaymentMethod, string? Reference, bool AsDraft = false,
    FundConsent? Consent = null)
    : ICommand<LoanDocumentResult>;

/// <summary>association_docs#154: posts the payout document a PayoutPending loan waits for - the loan is Active.
/// <c>AccountId</c> pays it: needed when the payout has no account yet, and replaces the one it has.</summary>
public sealed record PostLoanPayoutCommand(Guid Id, Guid? AccountId = null, FundConsent? Consent = null) : ICommand<LoanDocumentResult>;

/// <summary>The money document of a loan action (a payout Expense or a collection Income).</summary>
public sealed record LoanDocumentResult(Guid TransactionId, string Number);
