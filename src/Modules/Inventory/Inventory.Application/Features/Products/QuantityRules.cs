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
    /// <summary>UOM: by the LINE's unit (a balance is per (product, unit)). An unknown unit allows whole numbers only.</summary>
    public static async Task<bool> IsAllowedForUnitAsync(InventoryDbContext db, Guid unitOfMeasureId, decimal quantity, CancellationToken ct) =>
        quantity == decimal.Truncate(quantity)
        || await db.UnitsOfMeasure.Where(u => u.Id == unitOfMeasureId).Select(u => u.AllowsFractions).FirstOrDefaultAsync(ct);

    /// <summary>RVF-LOW (A6): the same rule when the caller already read the unit's <c>AllowsFractions</c>.</summary>
    public static bool IsAllowed(bool allowsFractions, decimal quantity) => allowsFractions || quantity == decimal.Truncate(quantity);

    /// <summary>By the product's DEFAULT unit (purchase-order lines and other one-unit-per-item paths). No default unit =
    /// whole numbers only.</summary>
    public static async Task<bool> IsAllowedAsync(InventoryDbContext db, Guid productId, decimal quantity, CancellationToken ct)
    {
        if (quantity == decimal.Truncate(quantity))
        {
            return true;
        }

        return await db.Products
            .Where(p => p.Id == productId)
            .Join(db.UnitsOfMeasure, p => p.UnitOfMeasureId, u => (Guid?)u.Id, (p, u) => u.AllowsFractions)
            .FirstOrDefaultAsync(ct);
    }
}
