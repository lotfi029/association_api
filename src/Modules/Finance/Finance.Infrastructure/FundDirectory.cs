using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>Fund names for the other modules (org-wide, names only); a program's pocket has its own.</summary>
internal sealed class FundDirectory(FinanceDbContext db) : IFundDirectory
{
    public async Task<IReadOnlyList<FundRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        Guid[] list = [.. ids.Distinct()];
        return await db.Funds.AsNoTracking().Where(f => list.Contains(f.Id))
            .Select(f => new FundRef(f.Id, f.Code, f.NameAr, f.IsActive)).ToListAsync(ct);
    }

    public async Task<FundRef?> GetForPurchasesAsync(bool forKitchen, CancellationToken ct = default) =>
        (await GetAsync([await ModuleFund.IdAsync(db, forKitchen ? FundModule.Kitchen : FundModule.Inventory, ct)], ct)).FirstOrDefault();
}
