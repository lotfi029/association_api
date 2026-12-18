using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Parties;

/// <summary>One pocket of a party account: (fund, sponsorship - null = the free pocket) and its posted balance.</summary>
internal sealed record PocketBalance(Guid FundId, Guid? SponsorshipId, decimal Posted);

/// <summary>
/// PTY phase 4 - pocket reads for moves, the free-fund change and close. <see cref="AvailableAsync"/> = posted − the Out
/// party lines of the account's live (Draft / Waiting) Finance documents on that pocket, so a move never takes money a
/// document already counts on. A non-handler helper: every caller passed its fund gate for the pockets it names (close and
/// the free-fund change read one account's whole set - per-method AMS0002 suppressions).
/// </summary>
internal static class PartyPockets
{
#pragma warning disable AMS0002 // one account's pockets, read by a caller that passed its fund gate (see the class comment)
    public static Task<decimal> PostedAsync(FinanceDbContext db, Guid accountId, Guid fundId, Guid? sponsorshipId, CancellationToken ct) =>
        db.PartyLedger.AsNoTracking()
            .Where(e => e.PartyAccountId == accountId && e.FundId == fundId && e.SponsorshipId == sponsorshipId)
            .SumAsync(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount, ct);

    public static async Task<decimal> AvailableAsync(
        FinanceDbContext db, Guid accountId, PartyType partyType, Guid? partyId, Guid fundId, Guid? sponsorshipId, CancellationToken ct)
    {
        decimal posted = await PostedAsync(db, accountId, fundId, sponsorshipId, ct);
        decimal held = await db.TransactionPartyLines.AsNoTracking()
            .Where(l => l.PartyType == partyType && l.PartyId == partyId && l.FundId == fundId && l.SponsorshipId == sponsorshipId
                && l.Direction == PartyDirection.Out)
            .Join(db.FinancialTransactions, l => l.TransactionId, t => t.Id, (l, t) => new { l.Amount, t.Status })
            .Where(x => x.Status == TransactionStatus.Draft || x.Status == TransactionStatus.PendingApproval)
            .SumAsync(x => x.Amount, ct);
        return posted - held;
    }

    public static async Task<IReadOnlyList<PocketBalance>> AllAsync(FinanceDbContext db, Guid accountId, CancellationToken ct)
    {
        var rows = await db.PartyLedger.AsNoTracking()
            .Where(e => e.PartyAccountId == accountId)
            .GroupBy(e => new { e.FundId, e.SponsorshipId })
            .Select(g => new { g.Key.FundId, g.Key.SponsorshipId, Posted = g.Sum(e => e.Direction == PartyDirection.In ? e.Amount : -e.Amount) })
            .ToListAsync(ct);
        return rows.Select(r => new PocketBalance(r.FundId, r.SponsorshipId, r.Posted)).ToList();
    }

    public static Task<bool> HasMovementAsync(FinanceDbContext db, Guid accountId, CancellationToken ct) =>
        db.PartyLedger.AsNoTracking().AnyAsync(e => e.PartyAccountId == accountId, ct);
#pragma warning restore AMS0002
}
