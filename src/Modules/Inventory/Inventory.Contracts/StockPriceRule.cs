using BuildingBlocks;

namespace Inventory.Contracts;

/// <summary>association_docs#249: the one rule of who is sent the prices of the stock. <c>StockPrices</c> of the Inventory reads it for the
/// documents and the reports, and the Suppliers module for the last price of its catalogue.</summary>
public static class StockPriceRule
{
    public static bool Shown(ICurrentUser user) => user.HasPermission(InventoryPermissions.Reports.View);
}
