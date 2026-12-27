using Finance.Contracts.Events;
using Finance.Contracts.Transactions;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Finance.Contracts.Parties;

/// <summary>An account a sponsorship document can be posted to: any active one.
/// <see cref="Available"/> = balance − what waiting expenses already hold on it.</summary>
public sealed record SponsorshipPostAccount(Guid Id, string Number, string NameAr, decimal Balance, decimal Available);

/// <summary>
/// PTY decision 14 (owner rule: whoever holds the permission finishes with no wait): the sponsorship engine posts its own
/// Finance document at once when the user picked an account and holds <c>Finance.Transactions.Submit</c>.
/// <para>
/// The second written exception to "cross-module writes are integration events" (the first is ADR-KV2-1,
/// <c>IKitchenStockPosting</c>): the document must be posted in the SAME transaction that confirms the payment or executes
/// the order, so a short account or fund refuses the whole action. The implementation opens a Finance context on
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

    /// <summary>The accounts a document may be posted to: every active one, the main box first.</summary>
    Task<IReadOnlyList<SponsorshipPostAccount>> GetAccountsAsync(CancellationToken ct);
}
