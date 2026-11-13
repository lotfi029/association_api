using Beneficiaries.Contracts;
using Inventory.Domain.Lending;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Beneficiaries;

/// <summary>RVF (H5): the lendings naming a need line - every status, the running ones apart. Org-wide, numbers only.</summary>
internal sealed class InventoryNeedLineUsageProbe(InventoryDbContext db) : INeedLineUsageProbe
{
#pragma warning disable AMS0002 // RVF: a need-line delete / close check - org-wide by design, numbers only.
    public async Task<NeedLineUsage> GetAsync(Guid lineId, CancellationToken ct = default)
    {
        var rows = await db.Lendings.AsNoTracking().Where(l => l.NeedLineId == lineId)
            .OrderBy(l => l.Number).Select(l => new { l.Number, l.Status }).ToListAsync(ct);
        return new NeedLineUsage("المخزون", "إعارات", [.. rows.Select(r => r.Number)],
            [.. rows.Where(r => r.Status is LendingStatus.Draft or LendingStatus.Active or LendingStatus.PartiallyReturned).Select(r => r.Number)]);
    }
#pragma warning restore AMS0002
}
