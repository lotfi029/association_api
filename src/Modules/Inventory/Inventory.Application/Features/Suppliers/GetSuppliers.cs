using BuildingBlocks.Messaging;
using Inventory.Contracts.Suppliers;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Suppliers;

internal sealed class GetSuppliersHandler(InventoryDbContext db) : IQueryHandler<GetSuppliersQuery, IReadOnlyList<SupplierSummary>>
{
    public async Task<Result<IReadOnlyList<SupplierSummary>>> HandleAsync(GetSuppliersQuery query, CancellationToken ct = default)
    {
        IQueryable<Domain.Suppliers.Supplier> suppliers = db.Suppliers;
        if (!query.IncludeInactive)
        {
            suppliers = suppliers.Where(s => s.IsActive);
        }

        if (query.SupplierType is not null && Enum.TryParse<SupplierType>(query.SupplierType, out SupplierType type))
        {
            suppliers = suppliers.Where(s => s.SupplierType == type);
        }

        List<SupplierSummary> summaries = await suppliers
            .OrderBy(s => s.NameAr)
            .Select(s => new SupplierSummary(
                s.Id, s.NameAr, s.NameEn, s.SupplierType.ToString(), s.Phone, s.Email,
                s.Address, s.ContactPerson, s.TaxNumber, s.Notes, s.IsActive))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<SupplierSummary>>(summaries);
    }
}
