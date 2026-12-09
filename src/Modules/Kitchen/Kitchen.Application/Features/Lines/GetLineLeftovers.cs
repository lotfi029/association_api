using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

/// <summary>KLF (H3): every closed line that still keeps materials, oldest close first - the «مواد متبقية على بنود مغلقة» list.
/// At most 500 lines.</summary>
internal sealed class GetLineLeftoversHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IWarehouseDirectory warehouses)
    : IQueryHandler<GetLineLeftoversQuery, IReadOnlyList<LineLeftover>>
{
    public async Task<Result<IReadOnlyList<LineLeftover>>> HandleAsync(GetLineLeftoversQuery query, CancellationToken ct = default)
    {
        List<(Guid LineId, Guid ItemId, decimal Qty)> rows = await LineLeftovers.ReadAsync(db, db.ProductionLines.ApplyKitchenScope(kitchenContext), ct);
        if (rows.Count == 0)
        {
            return Result.Success<IReadOnlyList<LineLeftover>>([]);
        }

        List<Guid> lineIds = [.. rows.Select(r => r.LineId).Distinct()];
        var lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => lineIds.Contains(l.Id))
            .Select(l => new { l.Id, l.Number, l.NameAr, l.MealId, l.WarehouseId, l.PlannedDate, l.ClosedAtUtc, l.LastRunAtUtc })
            .ToListAsync(ct);
        List<Guid> mealIds = [.. lines.Select(l => l.MealId).Distinct()];
        Dictionary<Guid, string> meals = await db.Meals.AsNoTracking().Where(m => mealIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.NameAr, ct);
        var items = (await stock.GetItemsAsync([.. rows.Select(r => r.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId);
        var whNames = (await warehouses.GetAllAsync("All", ct)).ToDictionary(w => w.Id, w => w.NameAr);
        ILookup<Guid, (Guid LineId, Guid ItemId, decimal Qty)> byLine = rows.ToLookup(r => r.LineId);

        return lines
            .OrderBy(l => l.ClosedAtUtc ?? l.LastRunAtUtc ?? DateTime.MaxValue).ThenBy(l => l.Number, StringComparer.Ordinal)
            .Take(500)
            .Select(l => new LineLeftover(
                l.Id, l.Number, l.NameAr ?? meals.GetValueOrDefault(l.MealId), l.WarehouseId,
                l.WarehouseId is { } w ? whNames.GetValueOrDefault(w) : null, l.PlannedDate, l.ClosedAtUtc ?? l.LastRunAtUtc,
                [.. byLine[l.Id].OrderBy(r => items.GetValueOrDefault(r.ItemId)?.NameAr, StringComparer.Ordinal)
                    .Select(r => new LineLeftoverItem(r.ItemId, items.GetValueOrDefault(r.ItemId)?.NameAr ?? "—",
                        items.GetValueOrDefault(r.ItemId)?.StockUomNameAr, decimal.Round(r.Qty, 3)))]))
            .ToList();
    }
}
