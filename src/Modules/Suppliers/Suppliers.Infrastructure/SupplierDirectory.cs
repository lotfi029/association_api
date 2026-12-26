using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;

namespace Suppliers.Infrastructure;

internal sealed class SupplierDirectory(SuppliersDbContext db) : ISupplierDirectory
{
    public async Task<IReadOnlyList<SupplierRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var rows = await db.Suppliers.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.NameAr, s.Type.Code, s.IsActive, s.SupplierTypeId })
            .ToListAsync(ct);
        ILookup<Guid, string> rules = await SupplierTypeRules.ByTypeAsync(db, [.. rows.Select(r => r.SupplierTypeId).Distinct()], ct);
        return [.. rows.Select(r => new SupplierRef(r.Id, r.NameAr, r.Code, r.IsActive, r.SupplierTypeId, [.. rules[r.SupplierTypeId]]))];
    }

    public async Task<IReadOnlyList<SupplierContactRef>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        ids.Count == 0
            ? []
            : await db.Suppliers.AsNoTracking()
                .Where(s => ids.Contains(s.Id))
                .Select(s => new SupplierContactRef(s.Id, s.NameAr, s.Phone, s.Email, s.IsActive))
                .ToListAsync(ct);

    public async Task<IReadOnlyList<SupplierDonorRef>> ListDonorsAsync(CancellationToken ct = default)
    {
        IQueryable<Guid> donorTypes = SupplierTypeRules.AllowedIds(db, SupplierFeatures.Sponsorship);
        return await db.Suppliers.AsNoTracking()
            .Where(s => donorTypes.Contains(s.SupplierTypeId))
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SupplierDonorRef(
                s.Id, s.NameAr, s.Type.Code, s.Phone, s.Email, s.ContactPerson, s.IsActive, s.CreatedAtUtc, s.Address, s.TaxNumber, s.Notes,
                s.SupplierTypeId, s.Type.NameAr))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> GetIdsByTypeAsync(string supplierType, CancellationToken ct = default)
    {
        IQueryable<Guid> typeIds = SupplierTypeRules.TypeIdsFor(db, supplierType);
        return await db.Suppliers.AsNoTracking()
            .Where(s => typeIds.Contains(s.SupplierTypeId))
            .Select(s => s.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Guid>> GetAllowedTypeIdsAsync(string feature, CancellationToken ct = default) =>
        await SupplierTypeRules.AllowedIds(db, feature).ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> SearchIdsByNameAsync(string? search, int take, CancellationToken ct = default) =>
        LikePattern.Contains(search) is not string pattern
            ? []
            : await db.Suppliers.AsNoTracking()
                .Where(s => EF.Functions.ILike(s.NameAr, pattern, LikePattern.EscapeChar))
                .OrderBy(s => s.Id)
                .Take(take)
                .Select(s => s.Id)
                .ToListAsync(ct);
}

/// <summary>PNK D13: the one place a type filter word becomes type ids. Donor = the Sponsorship rule, Vendor = the purchase
/// order rule, a feature name = its rule, anything else = a type code (case-insensitive).</summary>
internal static class SupplierTypeRules
{
    public static IQueryable<Guid> AllowedIds(SuppliersDbContext db, string feature) =>
        db.SupplierTypeRules.AsNoTracking().Where(r => r.Feature == feature).Select(r => r.SupplierTypeId);

    public static IQueryable<Guid> TypeIdsFor(SuppliersDbContext db, string word)
    {
        if (string.Equals(word, "Donor", StringComparison.OrdinalIgnoreCase))
        {
            return AllowedIds(db, SupplierFeatures.Sponsorship);
        }

        if (string.Equals(word, "Vendor", StringComparison.OrdinalIgnoreCase))
        {
            return AllowedIds(db, SupplierFeatures.PurchaseOrderSupplier);
        }

        if (SupplierFeatures.IsKnown(word))
        {
            return AllowedIds(db, word);
        }

        string code = word.Trim().ToLower();
        return db.SupplierTypes.AsNoTracking().Where(t => t.Code.ToLower() == code).Select(t => t.Id);
    }

    public static async Task<ILookup<Guid, string>> ByTypeAsync(SuppliersDbContext db, IReadOnlyCollection<Guid> typeIds, CancellationToken ct) =>
        (await db.SupplierTypeRules.AsNoTracking()
            .Where(r => typeIds.Contains(r.SupplierTypeId))
            .Select(r => new { r.SupplierTypeId, r.Feature })
            .ToListAsync(ct))
        .ToLookup(r => r.SupplierTypeId, r => r.Feature);
}
