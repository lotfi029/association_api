using Finance.Domain.Enums;
using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Parties;

/// <summary>A sponsor whose money was posted is a live use of the <see cref="SupplierFeatures.Sponsorship"/> rule: their type can't
/// change to one without it, or their page would leave its own history behind. The usage names their last posted income, and
/// the old party account («PTY_…») when it has movement; refused by the supplier update as <c>Supplier.HasSponsorships</c>.
/// Org-wide by design, numbers only. Income from a supplier whose type never allowed sponsorship is no such use.</summary>
internal sealed class FinanceSupplierUsageProbe(FinanceDbContext db, ISupplierDirectory suppliers) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // a supplier type change's usage check - org-wide by design, numbers only (no amounts leave).
    public async Task<IReadOnlyList<SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default)
    {
        if (!(await suppliers.GetAsync([supplierId], ct)).Any(s => s.Allows(SupplierFeatures.Sponsorship)))
        {
            return [];
        }

        List<string> numbers = await db.FinancialTransactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Income && t.Status == TransactionStatus.Approved && t.SourceSupplierId == supplierId)
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Number).Select(t => t.Number).Take(1).ToListAsync(ct);
        numbers.AddRange(await db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == PartyType.Sponsor && a.PartyId == supplierId && db.PartyLedger.Any(e => e.PartyAccountId == a.Id))
            .Select(a => a.Number).ToListAsync(ct));
        return [.. numbers.Select(n => new SupplierUsage(SupplierFeatures.Sponsorship, n))];
    }
#pragma warning restore AMS0002
}
