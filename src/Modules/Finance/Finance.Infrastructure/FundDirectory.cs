using Finance.Contracts.Funds;
using Finance.Domain.Enums;
using Finance.Domain.Funds;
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

    public async Task<SystemFundIds> GetSystemFundsAsync(CancellationToken ct = default)
    {
        var rows = await db.Funds.AsNoTracking().Where(f => f.IsSystem && (f.Kind == FundKind.General || f.Kind == FundKind.Kitchen))
            .OrderBy(f => f.CreatedAtUtc).Select(f => new { f.Id, f.Kind }).ToListAsync(ct);
        return new SystemFundIds(
            rows.FirstOrDefault(r => r.Kind == FundKind.General)?.Id, rows.FirstOrDefault(r => r.Kind == FundKind.Kitchen)?.Id);
    }
}
