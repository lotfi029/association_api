using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Domain.Documents;
using Inventory.Infrastructure.Access;

namespace Inventory.Application.Features.Documents;

/// <summary>association_docs#249: who is sent the prices and values of the stock - hidden on read, never stored redacted. A purchase
/// order's money and the kitchen's keep their own rules.</summary>
internal static class StockPrices
{
    public static bool Shown(ICurrentUser user) => user.HasPermission(InventoryPermissions.Reports.View);

    /// <summary>On one document: a draft receipt or opening balance shows its prices to who may edit it too (they type them), until
    /// it is done.</summary>
    public static bool ShownOn(ICurrentUser user, IWarehouseContext warehouses, StockDocument doc) =>
        ShownOn(user, warehouses, doc.DocType, doc.Status, doc.PrimaryWarehouseId);

    public static bool ShownOn(ICurrentUser user, IWarehouseContext warehouses, DocType type, DocStatus status, Guid? primaryWarehouseId) =>
        Shown(user)
        || status == DocStatus.Draft && type is DocType.PurchaseReceipt or DocType.OpeningBalance
            && user.HasPermission(DocTypes.For(type).Create) && primaryWarehouseId is { } own && WarehouseScopeGuard.CanOperate(warehouses, own);
}
