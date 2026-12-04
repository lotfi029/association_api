using BuildingBlocks;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts;
using Suppliers.Domain;

namespace Suppliers.Infrastructure;

/// <summary>FR-RPT-013, moved whole from Inventory's own N9-era <c>GetSupplierCatalogueReportHandler</c>
/// (<c>PartyReports.cs</c>) - master data, unscoped by warehouse (a catalogue link has no warehouse
/// of its own).</summary>
internal sealed class SupplierCatalogue(SuppliersDbContext db) : ISupplierCatalogue
{
    public async Task<(IReadOnlyList<SupplierCatalogueEntry> Rows, int TotalCount)> GetPageAsync(
        Guid? supplierId, string? supplierType, IReadOnlyCollection<Guid>? productIds, int page, int pageSize,
        CancellationToken ct = default)
    {
        IQueryable<SupplierProduct> catalogue = db.SupplierProducts.AsNoTracking();

        if (supplierId is { } id)
        {
            catalogue = catalogue.Where(c => c.SupplierId == id);
        }

        // null-vs-empty significant - see this interface's own doc comment.
        if (productIds is not null)
        {
            catalogue = catalogue.Where(c => productIds.Contains(c.ProductId));
        }

        if (!string.IsNullOrWhiteSpace(supplierType))
        {
            IQueryable<Guid> typeIds = SupplierTypeRules.TypeIdsFor(db, supplierType);
            catalogue = catalogue.Where(c => db.Suppliers.Any(s => s.Id == c.SupplierId && typeIds.Contains(s.SupplierTypeId)));
        }

        int totalCount = await catalogue.CountAsync(ct);
        List<SupplierCatalogueEntry> rows = await catalogue
            .OrderBy(c => c.SupplierId).ThenBy(c => c.Id)
            .Skip(page * pageSize).Take(pageSize)
            .Select(c => new SupplierCatalogueEntry(c.SupplierId, c.ProductId, c.SupplierSku, c.IsPreferred, c.LastKnownUnitValue))
            .ToListAsync(ct);

        return (rows, totalCount);
    }
}
