using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;

namespace Suppliers.Infrastructure;

internal sealed class SupplierDirectory(SuppliersDbContext db) : ISupplierDirectory
{
    public async Task<IReadOnlyList<SupplierRef>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        await db.Suppliers.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new SupplierRef(s.Id, s.NameAr, s.SupplierType.ToString(), s.IsActive))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<SupplierContactRef>> GetContactsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default) =>
        ids.Count == 0
            ? []
            : await db.Suppliers.AsNoTracking()
                .Where(s => ids.Contains(s.Id))
                .Select(s => new SupplierContactRef(s.Id, s.NameAr, s.Phone, s.Email, s.IsActive))
                .ToListAsync(ct);

    public async Task<IReadOnlyList<SupplierDonorRef>> ListDonorsAsync(CancellationToken ct = default) =>
        await db.Suppliers.AsNoTracking()
            .Where(s => s.SupplierType != SupplierType.Vendor)
            .OrderBy(s => s.NameAr).ThenBy(s => s.Id)
            .Select(s => new SupplierDonorRef(s.Id, s.NameAr, s.SupplierType.ToString(), s.Phone, s.Email, s.ContactPerson, s.IsActive, s.CreatedAtUtc, s.Address, s.TaxNumber, s.Notes))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Guid>> GetIdsByTypeAsync(string supplierType, CancellationToken ct = default)
    {
        if (!EnumInput.TryParseDefined(supplierType, out SupplierType type))
        {
            return [];
        }

        return await db.Suppliers.AsNoTracking()
            .Where(s => s.SupplierType == type)
            .Select(s => s.Id)
            .ToListAsync(ct);
    }
}
