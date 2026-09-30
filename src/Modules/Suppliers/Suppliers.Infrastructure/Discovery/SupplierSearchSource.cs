using BuildingBlocks;
using BuildingBlocks.Discovery;
using BuildingBlocks.Persistence;
using Finance.Contracts;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;
using Suppliers.Domain.Enums;

namespace Suppliers.Infrastructure.Discovery;

/// <summary>DA-2: the suppliers group under the supplier lookup's own rule (<c>GET /api/suppliers/lookup</c>: any of
/// <c>Inventory.Suppliers.View</c>, <c>Kitchen.Store.View</c>, <c>Finance.Transactions.Create</c>,
/// <c>Finance.Sponsorships.View</c>) — and like the lookup, the Arabic name and the type only. The type words are the
/// twins of association_web <c>enum-labels.ts</c> <c>supplierType</c>.</summary>
internal sealed class SupplierSearchSource(SuppliersDbContext db, ICurrentUser currentUser) : IGlobalSearchSource
{
    private static readonly Dictionary<SupplierType, string> TypeAr = new()
    {
        [SupplierType.Vendor] = "مورد",
        [SupplierType.DonorIndividual] = "متبرع فرد",
        [SupplierType.DonorOrganisation] = "متبرع مؤسسي",
        [SupplierType.Government] = "جهة حكومية",
        [SupplierType.Other] = "أخرى",
    };

    public async Task<IReadOnlyList<SearchGroup>> SearchAsync(string text, int take, CancellationToken ct = default)
    {
        bool allowed = currentUser.HasPermission(SuppliersPermissions.Suppliers.View)
            || currentUser.HasPermission(KitchenPermissions.Store.View)
            || currentUser.HasPermission(FinancePermissions.Transactions.Create)
            || currentUser.HasPermission(FinancePermissions.Sponsorships.View);
        if (!allowed)
        {
            return [];
        }

        string pattern = LikePattern.Contains(text)!;
        var rows = await db.Suppliers.AsNoTracking()
            .Where(s => EF.Functions.ILike(s.NameAr, pattern, LikePattern.EscapeChar)
                || s.NameEn != null && EF.Functions.ILike(s.NameEn, pattern, LikePattern.EscapeChar))
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Take(take)
            .Select(s => new { s.Id, s.NameAr, s.SupplierType })
            .ToListAsync(ct);

        var hits = rows.Select(s => new SearchHit(s.Id, s.NameAr, TypeAr.GetValueOrDefault(s.SupplierType), "supplier")).ToList();
        return hits.Count == 0 ? [] : [new SearchGroup("suppliers", "الموردون والمتبرعون", hits)];
    }
}
