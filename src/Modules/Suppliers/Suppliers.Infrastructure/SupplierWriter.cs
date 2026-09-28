using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;

namespace Suppliers.Infrastructure;

/// <summary>MC-A2: <see cref="ISupplierWriter"/>. FIX-2 (B9/B10): matches on the normalised Egyptian phone (both sides, in
/// memory - stored phones are never rewritten), active suppliers only with donor types first; an inactive-only match
/// or a phone-less walk-in with no exact active name match creates nothing. Otherwise creates the donor and saves at once -
/// its own <see cref="SuppliersDbContext"/>, its own connection.</summary>
internal sealed class SupplierWriter(SuppliersDbContext db) : ISupplierWriter
{
    public async Task<DonorWriteResult> CreateDonorAsync(string nameAr, string? phone, string supplierType, CancellationToken ct = default)
    {
        string name = nameAr.Trim();
        string? normalized = EgyptianPhone.Normalize(phone);
        if (normalized is not null)
        {
            var candidates = await db.Suppliers.AsNoTracking()
                .Where(s => s.Phone != null)
                .Select(s => new { s.Id, s.Phone, s.IsActive, s.SupplierType })
                .ToListAsync(ct);
            var matches = candidates.Where(s => EgyptianPhone.Normalize(s.Phone) == normalized).ToList();
            var active = matches.Where(s => s.IsActive)
                .OrderByDescending(s => s.SupplierType is SupplierType.DonorIndividual or SupplierType.DonorOrganisation)
                .FirstOrDefault();
            if (active is not null)
            {
                return new DonorWriteResult(active.Id, Created: false, DonorWriteOutcome.Matched);
            }

            if (matches.Count > 0)
            {
                return new DonorWriteResult(matches[0].Id, Created: false, DonorWriteOutcome.InactiveMatch);
            }
        }
        else
        {
            var byName = await db.Suppliers.AsNoTracking()
                .Where(s => s.IsActive && s.NameAr == name)
                .Select(s => new { s.Id, s.SupplierType })
                .ToListAsync(ct);
            var match = byName.OrderByDescending(s => s.SupplierType is SupplierType.DonorIndividual or SupplierType.DonorOrganisation).FirstOrDefault();
            return match is null
                ? new DonorWriteResult(null, Created: false, DonorWriteOutcome.PhoneRequired)
                : new DonorWriteResult(match.Id, Created: false, DonorWriteOutcome.Matched);
        }

        SupplierType type = Enum.TryParse(supplierType, out SupplierType parsed) && parsed is SupplierType.DonorIndividual or SupplierType.DonorOrganisation
            ? parsed
            : SupplierType.DonorIndividual;
        var donor = Supplier.Create(name, null, type, phone!.Trim(), null, null, null, null, "أُنشئ من عرض تبرع بالوجبات (المطبخ).");
        db.Suppliers.Add(donor);
        await db.SaveChangesAsync(ct);
        return new DonorWriteResult(donor.Id, Created: true, DonorWriteOutcome.Created);
    }
}
