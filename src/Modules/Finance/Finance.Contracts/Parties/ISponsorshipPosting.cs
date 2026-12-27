using Finance.Contracts.Events;
using Finance.Contracts.Transactions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Contracts.Parties;

/// <summary>An account a sponsorship document can be posted to: any active one.
/// <see cref="Available"/> = balance − what waiting expenses already hold on it.</summary>
public sealed record SponsorshipPostAccount(Guid Id, string Number, string NameAr, decimal Balance, decimal Available);

/// <summary>The pocket to close, with the code and name to make it by when its request hasn't arrived yet. <see cref="ToFundId"/> and
/// <see cref="Reason"/>: where what is left goes, and why; not needed for an empty pocket.</summary>
public sealed record PocketClose(Guid FundId, string Code, string NameAr, Guid? ToFundId, string? Reason);

public sealed record PocketPart(string AccountNameAr, decimal Amount);

/// <summary>What closing a program meets in Finance. <see cref="Waiting"/>: documents that wait to post on the pocket (it can't close).
/// <see cref="CanMove"/>: the caller may move what is left. The figures are null, and the parts empty, for a caller who may not see the
/// pocket's money.</summary>
public sealed record PocketCloseCheck(bool HasMoney, int Waiting, bool CanMove, decimal? Balance, IReadOnlyList<PocketPart> Parts);

/// <summary>
/// PTY decision 14 (owner rule: whoever holds the permission finishes with no wait): the sponsorship engine posts its own
/// Finance document at once when the user picked an account and holds <c>Finance.Transactions.Submit</c>.
/// <para>
/// The second written exception to "cross-module writes are integration events" (the first is ADR-KV2-1,
/// <c>IKitchenStockPosting</c>): the document must be posted in the SAME transaction that confirms the payment or executes
/// the order, so a short account or fund refuses the whole action. The same holds for closing
/// a program: its money moves in the transaction that closes it (<see cref="ClosePocketAsync"/>). The implementation opens a Finance context on
/// <paramref name="caller"/>'s connection and current transaction and runs only Finance's own draft writer, submit rules
/// and <c>TransactionApproval</c> - one commit or one rollback covers both schemas. The caller checks the permission; the
/// implementation checks the fund scope like any submit. The outbox event is still enqueued by the caller: Finance's
/// handler finds the document and does nothing.
/// </para>
/// </summary>
public interface ISponsorshipPosting
{
    /// <summary>Creates (or finds) the payment's Draft income and posts it to <paramref name="accountId"/>.</summary>
    Task<Result<Guid>> PostPaymentAsync(
        DbContext caller, SponsorPaymentConfirmed payment, Guid accountId, Guid employeeId, CancellationToken ct);

    /// <summary>Creates (or finds) the cash order's Draft expense and posts it to <paramref name="accountId"/>. A short fund is
    /// 409 <c>Finance.FundShort</c>; <paramref name="consent"/> is the user's answer to it (association_docs#157).</summary>
    Task<Result<Guid>> PostOrderAsync(
        DbContext caller, SponsorOrderExecuted order, Guid accountId, Guid employeeId, FundConsent? consent, CancellationToken ct);

    /// <summary>What <see cref="ClosePocketAsync"/> would ask. No lock: it decides again.</summary>
    Task<PocketCloseCheck> GetCloseCheckAsync(Guid fundId, CancellationToken ct);

    /// <summary>Moves what is left in a program's pocket to another fund and stops the pocket, in the transaction that closes the
    /// program (association_docs#221). Money left needs <c>Finance.Funds.AllowNegative</c>, a target and a reason; a waiting
    /// document refuses it.</summary>
    Task<Result> ClosePocketAsync(DbContext caller, PocketClose close, Guid employeeId, CancellationToken ct);

    /// <summary>The accounts a document may be posted to: every active one, the main box first.</summary>
    Task<IReadOnlyList<SponsorshipPostAccount>> GetAccountsAsync(CancellationToken ct);
}
