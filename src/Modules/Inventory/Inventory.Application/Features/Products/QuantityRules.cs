using Inventory.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Application.Features.Products;

/// <summary>
/// RV3 (INV-F5): FR-UOM-002 - a product whose unit does not allow fractions only takes whole
/// quantities. Receipts, distributions and kitchen issues already checked this inline; transfers
/// (lines and received quantities), returns, adjustment counts and purchase-order lines did not, so
/// 2.5 "piece" could enter stock and then never leave it (a distribution of 0.5 is refused). One rule,
/// called from every one of those write paths; each returns its own module's
/// <c>QuantityMustBeInteger</c> (400).
/// </summary>
internal static class QuantityRules
{
    public static async Task<bool> IsAllowedAsync(InventoryDbContext db, Guid productId, decimal quantity, CancellationToken ct)
    {
        if (quantity == decimal.Truncate(quantity))
        {
            return true;
        }

        return await db.Products
            .Where(p => p.Id == productId)
            .Join(db.UnitsOfMeasure, p => p.UnitOfMeasureId, u => u.Id, (p, u) => u.AllowsFractions)
            .FirstOrDefaultAsync(ct);
    }
}
