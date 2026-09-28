using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;
using Suppliers.Domain;
using Suppliers.Domain.Enums;

namespace Suppliers.Infrastructure;

/// <summary>MC-A2: <see cref="ISupplierWriter"/>. Matches on the phone's digits (any supplier, active first), else
/// creates the donor and saves at once - its own <see cref="SuppliersDbContext"/>, its own connection.</summary>
internal sealed class SupplierWriter(SuppliersDbContext db) : ISupplierWriter
{
    public async Task<DonorWriteResult> CreateDonorAsync(string nameAr, string? phone, string supplierType, CancellationToken ct = default)
    {
        string digits = new([.. (phone ?? string.Empty).Where(char.IsDigit)]);
        if (digits.Length > 0)
        {
            var candidates = await db.Suppliers.AsNoTracking()
                .Where(s => s.Phone != null)
                .Select(s => new { s.Id, s.Phone, s.IsActive })
                .ToListAsync(ct);
            var match = candidates
                .Where(s => new string([.. s.Phone!.Where(char.IsDigit)]) == digits)
                .OrderByDescending(s => s.IsActive)
                .FirstOrDefault();
            if (match is not null)
            {
                return new DonorWriteResult(match.Id, Created: false);
            }
        }

        SupplierType type = Enum.TryParse(supplierType, out SupplierType parsed) && parsed is SupplierType.DonorIndividual or SupplierType.DonorOrganisation
            ? parsed
            : SupplierType.DonorIndividual;
        var donor = Supplier.Create(nameAr.Trim(), null, type, string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(), null, null, null, null,
            "أُنشئ من عرض تبرع بالوجبات (المطبخ).");
        db.Suppliers.Add(donor);
        await db.SaveChangesAsync(ct);
        return new DonorWriteResult(donor.Id, Created: true);
    }
}
