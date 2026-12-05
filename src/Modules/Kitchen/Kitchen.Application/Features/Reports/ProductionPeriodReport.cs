using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetProductionPeriodReportValidator : AbstractValidator<GetProductionPeriodReportQuery>
{
    public GetProductionPeriodReportValidator() => this.ApplyDateRangeRules(q => (DateOnly?)q.From, q => (DateOnly?)q.To);
}

/// <summary>
/// PNK D15: the production report for a date range (replaces the season report) - the lines planned in the range, optionally on one
/// fund, warehouse or sponsor: production, meals out, the materials reconciliation and the sponsors. Money is hidden without
/// Kitchen.Costing.View. A fixed number of queries whatever the row count.
/// </summary>
internal sealed class GetProductionPeriodReportHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetProductionPeriodReportQuery, ProductionPeriodReport>
{
    public async Task<Result<ProductionPeriodReport>> HandleAsync(GetProductionPeriodReportQuery q, CancellationToken ct = default)
    {
        (DateOnly from, DateOnly to, Guid? fund, Guid? warehouse, Guid? sponsor) = (q.From, q.To, q.FundId, q.WarehouseId, q.SponsorSupplierId);
        List<ProductionLine> lines = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(l => l.PlannedDate >= from && l.PlannedDate <= to && (fund == null || l.FundId == fund) && (warehouse == null || l.WarehouseId == warehouse)
                && (sponsor == null || l.SponsorSupplierId == sponsor) && (l.Status != ProductionLineStatus.Cancelled || l.RunCount > 0))
            .ToListAsync(ct);
        List<Guid> lineIds = [.. lines.Select(l => l.Id)];

        Dictionary<Guid, LineMoney> money = await LineMoneyReader.ReadAsync(db, lineIds, ct);
        decimal cost = money.Values.Sum(m => m.Actual);
        int produced = lines.Sum(l => l.ProducedServings);
        int runs = await db.ProductionRuns.ApplyKitchenScope(kitchenContext).CountAsync(r => lineIds.Contains(r.LineId), ct);

        List<Guid> transfers = await db.MaterialRequests.ApplyKitchenScope(kitchenContext)
            .Where(r => r.LineId != null && lineIds.Contains(r.LineId.Value) && r.TransferDocumentId != null)
            .Select(r => r.TransferDocumentId!.Value).Distinct().ToListAsync(ct);
        decimal transitLoss = transfers.Count == 0 ? 0
            : (await stock.GetDocumentsAsync(transfers, ct)).SelectMany(d => d.Lines).Select(Production.TransferLines.Item).Sum(i => i.TransitLossValue ?? 0);

        var batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(b => lineIds.Contains(b.ProductionLineId))
            .Select(b => new { b.Id, b.ProductionLineId, b.ProducedQty, b.RemainingQty, b.InWarehouseQty }).ToListAsync(ct);
        List<Guid> batchIds = [.. batches.Select(b => b.Id)];
        var waste = await db.MealWaste.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(w => batchIds.Contains(w.MealBatchId))
            .GroupBy(w => new { w.MealBatchId, w.Reason }).Select(g => new { g.Key.MealBatchId, g.Key.Reason, Qty = g.Sum(w => w.Quantity) }).ToListAsync(ct);
        var wastedByBatch = waste.GroupBy(w => w.MealBatchId).ToDictionary(g => g.Key, g => g.Sum(w => w.Qty));

        // D10: servings moved to a warehouse are neither remaining in the kitchen nor distributed.
        int Distributed(IEnumerable<Guid> onLines)
        {
            HashSet<Guid> set = [.. onLines];
            return batches.Where(b => set.Contains(b.ProductionLineId))
                .Sum(b => b.ProducedQty - b.RemainingQty - b.InWarehouseQty - wastedByBatch.GetValueOrDefault(b.Id));
        }

        int mealsProduced = batches.Sum(b => b.ProducedQty);
        int remaining = batches.Sum(b => b.RemainingQty);
        int wasted = waste.Sum(w => w.Qty);

        List<LineItemBalance> balances = await LineMaterials.BalancesAsync(db, lineIds, ct);
        Dictionary<Guid, decimal> consumedValues = await db.LineMaterialMovements.AsNoTracking()
            .Where(m => lineIds.Contains(m.LineId) && m.Kind == LineMaterialKind.Consumed)
            .GroupBy(m => m.ItemId).Select(g => new { ItemId = g.Key, Value = g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.ItemId, x => x.Value, ct);
        List<Guid> itemIds = [.. balances.Select(b => b.ItemId).Distinct()];
        Dictionary<Guid, string> items = itemIds.Count == 0 ? [] : (await stock.GetItemsAsync(itemIds, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);

        bool visible = currentUser.HasPermission(KitchenPermissions.Costing.View);
        decimal? Money(decimal value) => visible ? decimal.Round(value, 2) : null;

        List<ProductionPeriodMaterial> materials = [.. balances.GroupBy(b => b.ItemId).Select(g =>
        {
            decimal received = g.Sum(b => b.Received - b.ReceiptCancelled);
            decimal fromShared = g.Sum(b => b.FromShared);
            decimal returned = g.Sum(b => b.Returned);
            return new ProductionPeriodMaterial(
                g.Key, items.GetValueOrDefault(g.Key), received, fromShared, returned, received + fromShared - returned, g.Sum(b => b.Consumed), g.Sum(b => b.Wasted),
                g.Sum(b => b.Released), g.Sum(b => b.Retained), Money(consumedValues.GetValueOrDefault(g.Key)));
        }).OrderBy(m => m.ItemNameAr, StringComparer.Ordinal).ThenBy(m => m.ItemId)];

        var bySponsor = lines.Where(l => l.SponsorSupplierId != null).GroupBy(l => l.SponsorSupplierId!.Value).ToList();
        Dictionary<Guid, string> sponsorNames = await Sponsors.NamesAsync(suppliers, bySponsor.Select(g => (Guid?)g.Key), ct);
        List<ProductionPeriodSponsor> sponsors = [.. bySponsor.Select(g => new ProductionPeriodSponsor(
            g.Key, sponsorNames.GetValueOrDefault(g.Key), g.Count(), g.Where(l => l.Status != ProductionLineStatus.Cancelled).Sum(l => l.PlannedServings),
            g.Sum(l => l.ProducedServings), Distributed(g.Select(l => l.Id)), Money(g.Sum(l => money.TryGetValue(l.Id, out LineMoney? m) ? m.Actual : 0))))
            .OrderBy(s => s.SupplierNameAr, StringComparer.Ordinal).ThenBy(s => s.SupplierId)];

        return new ProductionPeriodReport(
            from, to, fund, warehouse,
            new ProductionPeriodProduction(
                lines.Count, runs, lines.Where(l => l.Status != ProductionLineStatus.Cancelled).Sum(l => l.PlannedServings), produced, Money(cost),
                visible ? LineMoneyReader.PerServing(cost, produced) : null, Money(money.Values.Sum(m => m.Waste)), Money(transitLoss),
                Money(money.Values.Sum(m => m.Materials)), Money(money.Values.Sum(m => m.Other))),
            new ProductionPeriodMeals(mealsProduced, Distributed(lineIds), wasted, remaining, waste.Where(w => w.Reason == MealWasteReason.Expired).Sum(w => w.Qty)),
            materials, sponsors);
    }
}
