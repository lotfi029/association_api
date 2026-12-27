using Finance.Domain.Enums;
using Finance.Domain.Reconciliations;
using Finance.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Access;

/// <summary>
/// Everything on an account, of every fund. An account's balance, its bank check or cash count, the dates that check locks and
/// its statement are facts of the ACCOUNT: filtered by the caller's funds they would show a false difference, or let a posting
/// into a locked period. So the reads here skip <c>ApplyFundScope</c> on purpose.
/// <para>
/// <b>The caller gates the account first</b> (<c>ApplyFundScope</c> on the account, or on the reconciliation that belongs to
/// it; 404) and passes only gated ids. Amounts and dates may be shown to that caller; a document of a fund outside their scope
/// is never named - read it through <c>ApplyFundScope</c> and show <see cref="OtherFundMovement"/> in its place.
/// </para>
/// </summary>
internal static class WholeAccount
{
    /// <summary>What a caller reads in place of the party of a movement whose document they may not see.</summary>
    public const string OtherFundMovement = "حركة من صندوق آخر";

#pragma warning disable AMS0002 // the movements of accounts the caller already scope-checked - see the class comment
    /// <summary>The movements of accounts. A transfer between two funds is not one: its two rows cancel out inside the account, so
    /// it is neither money in or out of it nor a line of its bank check.</summary>
    public static IQueryable<MoneyLedgerEntry> Ledger(FinanceDbContext db) =>
        db.MoneyLedger.AsNoTracking().Where(e => e.EntryType != LedgerEntryType.FundOut && e.EntryType != LedgerEntryType.FundIn);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // every movement on ONE account the caller already scope-checked - see the class comment
    /// <summary>One account's movements.</summary>
    public static IQueryable<MoneyLedgerEntry> Ledger(FinanceDbContext db, Guid accountId) => Ledger(db).Where(e => e.AccountId == accountId);
#pragma warning restore AMS0002

#pragma warning disable AMS0002 // every check of accounts the caller already scope-checked - see the class comment
    public static IQueryable<Reconciliation> Reconciliations(FinanceDbContext db, IReadOnlyCollection<Guid> accountIds) =>
        db.Reconciliations.AsNoTracking().Where(r => accountIds.Contains(r.AccountId));
#pragma warning restore AMS0002
}
