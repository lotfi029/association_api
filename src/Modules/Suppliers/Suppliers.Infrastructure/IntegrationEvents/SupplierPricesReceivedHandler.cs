using BuildingBlocks.Events;
using BuildingBlocks.Persistence;
using Microsoft.EntityFrameworkCore;
using Suppliers.Contracts.Events;
using Suppliers.Domain;

namespace Suppliers.Infrastructure.IntegrationEvents;

/// <summary>
/// KPW: a received price the receiver chose to keep («تحديث سعر الصنف؟») becomes the item's last known price for the
/// supplier - the active catalogue link is updated, or created (not preferred) when there is none. A missing or inactive
/// supplier is skipped (a business fact, never a throw - the outbox would retry it forever). Replays write the same value.
/// </summary>
internal sealed class SupplierPricesReceivedHandler(SuppliersDbContext db) : IIntegrationEventHandler<SupplierPricesReceived>
{
    public async Task HandleAsync(SupplierPricesReceived @event, CancellationToken ct = default)
    {
        if (!await db.Suppliers.AnyAsync(s => s.Id == @event.SupplierId, ct))
        {
            return;
        }

        // One price per item: the last line of an item on the receipt wins.
        var prices = @event.Lines.Where(l => l.UnitValue > 0)
            .GroupBy(l => l.ItemId).ToDictionary(g => g.Key, g => decimal.Round(g.Last().UnitValue, 2, MidpointRounding.AwayFromZero));
        if (prices.Count == 0)
        {
            return;
        }

        List<Guid> itemIds = [.. prices.Keys];
        List<SupplierProduct> links = await db.SupplierProducts
            .Where(p => p.SupplierId == @event.SupplierId && p.IsActive && itemIds.Contains(p.ProductId)).ToListAsync(ct);
        foreach ((Guid itemId, decimal value) in prices)
        {
            if (links.FirstOrDefault(p => p.ProductId == itemId) is { } link)
            {
                link.Update(link.SupplierSku, value, link.Notes);
            }
            else
            {
                db.SupplierProducts.Add(SupplierProduct.Create(@event.SupplierId, itemId, null, value, false, null).ValueOrThrow());
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
