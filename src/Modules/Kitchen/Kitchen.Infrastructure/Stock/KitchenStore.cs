using Kitchen.Domain.Errors;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Infrastructure.Stock;

/// <summary>KL-A6: the default kitchen warehouse («مخازن المطبخ», <c>IsDefault</c>) for a document with no production line.
/// No default → 409 <c>KitchenStock.StoreMissing</c>.</summary>
internal static class KitchenStore
{
    public static async Task<Result<Guid>> ResolveAsync(KitchenDbContext db, CancellationToken ct)
    {
        Guid? warehouseId = await db.KitchenWarehouses.AsNoTracking().Where(w => w.IsDefault).Select(w => (Guid?)w.WarehouseId).FirstOrDefaultAsync(ct);
        return warehouseId is { } id ? id : SupplyErrors.StoreMissing;
    }
}
