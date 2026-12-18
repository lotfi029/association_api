using Finance.Domain.Parties;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Parties;

/// <summary>PTY rule 10: a sponsor whose party account has movement (any <c>PartyLedger</c> row) is a live use of the
/// <see cref="SupplierFeatures.Sponsorship"/> rule - his type can't change to one without it (a Vendor), or his pockets and
/// statement would belong to a party that may not hold money. The usage is the account number (<c>PTY_…</c>), refused by the
/// supplier update as <c>Supplier.HasSponsorships</c>. Org-wide by design, numbers only.</summary>
internal sealed class FinanceSupplierUsageProbe(FinanceDbContext db) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // a supplier type change's usage check - org-wide by design, the account number only (no amounts leave).
    public async Task<IReadOnlyList<SupplierUsage>> LiveUsageAsync(Guid supplierId, CancellationToken ct = default) =>
        await db.PartyAccounts.AsNoTracking()
            .Where(a => a.PartyType == PartyType.Sponsor && a.PartyId == supplierId
                && db.PartyLedger.Any(e => e.PartyAccountId == a.Id))
            .Select(a => new SupplierUsage(SupplierFeatures.Sponsorship, a.Number))
            .ToListAsync(ct);
#pragma warning restore AMS0002
}
