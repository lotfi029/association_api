using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Finance.Infrastructure.Sponsorships;

/// <summary>RVF (review, supplier type): the sponsorships that keep a supplier a sponsor - Draft, Active or Suspended, either
/// model, every fund (numbers only). A supplier switched to Vendor while one of these is open would leave a sponsorship whose
/// sponsor the sponsorship rules refuse (D-FIN-2).</summary>
internal sealed class FinanceSupplierUsageProbe(FinanceDbContext db) : ISupplierUsageProbe
{
#pragma warning disable AMS0002 // RVF: a supplier-type change's usage check - org-wide by design, numbers only.
    public async Task<IReadOnlyList<string>> LiveDonorDocumentsAsync(Guid supplierId, CancellationToken ct = default) =>
        await db.Sponsorships.AsNoTracking()
            .Where(s => s.SponsorSupplierId == supplierId
                && (s.Status == SponsorshipStatus.Draft || s.Status == SponsorshipStatus.Active || s.Status == SponsorshipStatus.Suspended))
            .OrderBy(s => s.Number)
            .Select(s => s.Number)
            .ToListAsync(ct);
#pragma warning restore AMS0002
}
