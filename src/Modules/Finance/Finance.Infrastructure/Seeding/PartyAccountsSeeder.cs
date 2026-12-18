using BuildingBlocks;
using Finance.Infrastructure.Parties;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace Finance.Infrastructure.Seeding;

/// <summary>
/// PTY (Seed.PartyAccountsV1): the party ledger starts from zero (no backfill of sponsors or families - the owner's "from
/// start"), but the invariant "per fund, cash = sponsor pockets + association pocket" must hold from the first day. So, once,
/// while <c>fin.PartyLedger</c> is still empty, the association account «الجمعية» is opened and given one GeneralIncome row
/// per fund for that fund's whole cash (Σ <c>MoneyLedger</c>) - all money before this release is the association's. No marker:
/// a non-empty party ledger means the step ran (rows are never deleted - insert-only). Runs in its own transaction after
/// <see cref="FinanceSeeder"/>. System-authored at startup with no caller to scope (the <see cref="LoanRepackSeeder"/> shape),
/// hence the AMS0002 pragma - listed in CLAUDE.md.
/// </summary>
internal static class PartyAccountsSeeder
{
#pragma warning disable AMS0002 // system-authored startup seed of the association's opening pockets - see class doc comment
    public static async Task SeedAsync(FinanceDbContext db, TimeProvider timeProvider, ILogger logger, CancellationToken ct)
    {
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.PartyLedger.AnyAsync(ct))
        {
            return;
        }

        var cash = await db.MoneyLedger.AsNoTracking()
            .GroupBy(e => e.FundId)
            .Select(g => new { FundId = g.Key, Total = g.Sum(e => e.Amount) })
            .ToListAsync(ct);
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        int written = 0;
        foreach (var fund in cash.Where(c => c.Total != 0).OrderBy(c => c.FundId))
        {
            await PartyLedgerWriter.StageOpeningAsync(db, fund.FundId, fund.Total, today, null, nowUtc, ct);
            written++;
        }

        if (written == 0)
        {
            return;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("Party accounts: opened the association account with {Funds} fund pocket(s) for the existing cash.", written);
    }
#pragma warning restore AMS0002
}
