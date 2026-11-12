using Beneficiaries.Contracts;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure.Beneficiaries;

/// <summary>RVF (H5): the sponsorships naming a need line - every status, the running ones apart. Org-wide, numbers only.</summary>
internal sealed class FinanceNeedLineUsageProbe(FinanceDbContext db) : INeedLineUsageProbe
{
#pragma warning disable AMS0002 // RVF: a need-line delete / close check - org-wide by design, numbers only.
    public async Task<NeedLineUsage> GetAsync(Guid lineId, CancellationToken ct = default)
    {
        var rows = await db.Sponsorships.AsNoTracking().Where(s => s.NeedLineId == lineId)
            .OrderBy(s => s.Number).Select(s => new { s.Number, s.Status }).ToListAsync(ct);
        return new NeedLineUsage("المالية", "كفالات", [.. rows.Select(r => r.Number)],
            [.. rows.Where(r => r.Status is SponsorshipStatus.Draft or SponsorshipStatus.Active or SponsorshipStatus.Suspended).Select(r => r.Number)]);
    }
#pragma warning restore AMS0002
}
