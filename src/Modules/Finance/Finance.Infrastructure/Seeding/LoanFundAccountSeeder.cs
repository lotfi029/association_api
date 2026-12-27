using BuildingBlocks;
using BuildingBlocks.Persistence;
using Finance.Domain.Accounts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// LOAN-DELIVERY D-LD-1 (review §2.2, W-2): one cash box «خزينة القرض الحسن» in the loan fund, opening balance 0, seeded
/// <b>only when the loan fund has no account at all</b> (active or inactive). No marker: accounts are never deleted
/// (BR-007), so any account - even a deactivated one - means the fund is already set up, and the seed is never re-asserted.
/// The number comes from the v1 generator (<c>fac</c>, as <c>CreateAccountHandler</c>); a zero opening balance writes no
/// ledger row (the same rule as CreateAccount). Runs after <see cref="FinanceSeeder"/> (the fund is saved) in its own
/// transaction. System-authored at startup with no caller to scope (the <see cref="LoanRepackSeeder"/> shape), hence the
/// AMS0002 pragma - listed in CLAUDE.md.
/// </summary>
internal static class LoanFundAccountSeeder
{
    public const string AccountNameAr = "خزينة القرض الحسن";

    /// <summary>KXF-6 (P4): the seeded account's note - Arabic only (the decision is D-LD-1; its id stays here, never in the
    /// stored text the web shows). Idempotency never reads it: the skip test is "the loan fund has any account".</summary>
    public const string SeededNoteAr = "أُنشئ تلقائيًا مرة واحدة لأن صندوق القرض الحسن لم يكن له حساب.";

    /// <summary>The English note written before KXF-6; the <c>KXF6LoanAccountNoteAr</c> migration corrects stored rows.</summary>
    public const string LegacyNoteEn = "D-LD-1: seeded once because the loan fund had no account.";

#pragma warning disable AMS0002 // system-authored startup seed of the loan fund's first account - see class doc comment
    public static async Task SeedAsync(FinanceDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);

        Guid? fundId = await db.Funds.Where(f => f.Kind == FundKind.Loan).Select(f => (Guid?)f.Id).FirstOrDefaultAsync(ct);
        if (fundId is not Guid loanFundId)
        {
            logger.LogWarning("Loan fund account: no loan fund exists - nothing seeded.");
            return;
        }

        if (await db.FinancialAccounts.AnyAsync(a => a.FundId == loanFundId, ct))
        {
            return;
        }

        string number = await DocumentNumbering.NextAsync(db, "fac", "FAC", ct);
        FinancialAccount account = FinancialAccount.Create(
            number, AccountNameAr, AccountType.Cash, loanFundId, null, null, null, null, null, 0m,
            OrganizationCalendar.Today(timeProvider), SeededNoteAr).ValueOrThrow();
        account.MarkMain().ThrowIfFailed(); // the only cash box of the fund
        db.FinancialAccounts.Add(account);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("Loan fund account: seeded {AccountNumber} «{AccountName}» in the loan fund (opening balance 0).", number, AccountNameAr);
    }
#pragma warning restore AMS0002
}
