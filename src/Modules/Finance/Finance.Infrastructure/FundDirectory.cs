using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Finance.Infrastructure;

/// <summary>SPN: fund names for the sponsorship engine (org-wide, names only).</summary>
internal sealed class FundDirectory(FinanceDbContext db) : IFundDirectory
{
    public async Task<IReadOnlyList<FundRef>> ListAsync(bool activeOnly, CancellationToken ct = default) =>
        await db.Funds.AsNoTracking().Where(f => !activeOnly || f.IsActive)
            .OrderBy(f => f.Kind).ThenBy(f => f.Code)
            .Select(f => new FundRef(f.Id, f.Code, f.NameAr, f.IsActive)).ToListAsync(ct);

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
