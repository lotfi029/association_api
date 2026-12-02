using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Runs;

/// <summary>KV2-K7 (BRD PR-2, PR-5): what a run of a line needs per serving and what is available - one computation for the
/// preview and the confirm.</summary>
internal static class RunRules
{
    /// <summary>PR-5 (D-14): above this % difference between planned and actual consumption, a reason is required.</summary>
    public const decimal VariancePercent = 10m;

    public sealed record Need(Guid ItemId, decimal PerServing, bool IsExtra, bool Overhead);

    /// <summary>Per item: the per-serving requirement (recipe + approved extras, Σ planned total ÷ planned servings).</summary>
    public static async Task<List<Need>> NeedsAsync(KitchenDbContext db, ProductionLine line, CancellationToken ct) =>
        [.. (await LineMaterials.IngredientsAsync(db, [line.Id], ct))
            .GroupBy(i => i.ItemId)
            // KV2-RV (23): an extra row carries its own per-serving share (its quantity over the servings open when it was approved).
            .Select(g => new Need(
                g.Key,
                g.Where(i => !i.IsExtra).Sum(i => i.PlannedTotal) / line.PlannedServings + g.Where(i => i.IsExtra).Sum(i => i.PlannedPerServing),
                g.All(i => i.IsExtra),
                g.All(i => i.IsExtra && i.ChargeToOverhead)))];

    public static decimal Planned(Need n, int servings) => decimal.Round(n.PerServing * servings, 3);

    /// <summary>PR-2: min over ingredients of floor(available ÷ per serving).</summary>
    public static int MaxProducible(IReadOnlyList<Need> needs, IReadOnlyDictionary<Guid, (decimal Retained, decimal Shared)> available) =>
        needs.Where(n => n.PerServing > 0)
            .Select(n => (int)Math.Floor((available.GetValueOrDefault(n.ItemId).Retained + available.GetValueOrDefault(n.ItemId).Shared) / n.PerServing))
            .DefaultIfEmpty(0).Min();
}

/// <summary>PR-2: the run preview - per ingredient the planned quantity for the servings, what the line retains and the shared
/// stock, and the maximum producible servings.</summary>
internal sealed class GetRunPreviewHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock) : IQueryHandler<GetRunPreviewQuery, RunPreview>
{
    public async Task<Result<RunPreview>> HandleAsync(GetRunPreviewQuery query, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(l => l.Id == query.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        if (!line.IsApproved)
        {
            return line.IsOpen ? LineErrors.NotApproved : LineErrors.NotOpen;
        }

        KitchenStoreInfo? store = await stock.GetStoreAsync(line.KitchenId, ct);
        if (store is null)
        {
            return SupplyErrors.StoreMissing;
        }

        List<RunRules.Need> needs = await RunRules.NeedsAsync(db, line, ct);
        Dictionary<Guid, (decimal Retained, decimal Shared)> available = await LineStock.AvailableAsync(db, stock, line.KitchenId, store.WarehouseId, line.Id, ct);
        IReadOnlyDictionary<Guid, decimal> rates = await stock.GetRatesAsync(store.WarehouseId, [.. needs.Select(n => n.ItemId)], ct);
        var names = (await stock.GetItemsAsync([.. needs.Select(n => n.ItemId)], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        int servings = query.Servings ?? Math.Max(1, line.OpenServings);
        return new RunPreview(
            line.Id, servings, line.OpenServings, RunRules.MaxProducible(needs, available),
            [.. needs.OrderBy(n => n.IsExtra).ThenBy(n => names.GetValueOrDefault(n.ItemId), StringComparer.Ordinal).Select(n =>
            {
                (decimal retained, decimal shared) = available.GetValueOrDefault(n.ItemId);
                return new RunPreviewItem(n.ItemId, names.GetValueOrDefault(n.ItemId), decimal.Round(n.PerServing, 6), RunRules.Planned(n, servings), retained, shared,
                    retained + shared, rates.GetValueOrDefault(n.ItemId), n.IsExtra);
            })]);
    }
}

/// <summary>Run rows with their lines (item names, the batch number) - a fixed number of queries.</summary>
internal static class RunReads
{
    public static async Task<IReadOnlyList<ProductionRunSummary>> SummariesAsync(
        KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IQueryable<ProductionRun> query, CancellationToken ct)
    {
        List<ProductionRun> runs = await query.ApplyKitchenScope(kitchenContext).AsNoTracking().OrderBy(r => r.EndAtUtc).ThenBy(r => r.Number).ToListAsync(ct);
        List<Guid> ids = [.. runs.Select(r => r.Id)];
        List<ProductionRunLine> lines = await db.ProductionRunLines.AsNoTracking().Where(l => ids.Contains(l.RunId)).ToListAsync(ct);
        List<Guid> lineIds = [.. runs.Select(r => r.LineId).Distinct()];
        Dictionary<Guid, string> lineNumbers = await db.ProductionLines.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(l => lineIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Number, ct);
        List<Guid> batchIds = [.. runs.Where(r => r.BatchId != null).Select(r => r.BatchId!.Value)];
        Dictionary<Guid, string> batches = await db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking().Where(b => batchIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Number, ct);
        var names = (await stock.GetItemsAsync([.. lines.Select(l => l.ItemId).Distinct()], ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
        return [.. runs.Select(r => new ProductionRunSummary(
            r.Id, r.Number, r.LineId, lineNumbers.GetValueOrDefault(r.LineId), r.RunDate, r.StartAtUtc, r.EndAtUtc, decimal.Round(r.Hours, 2), r.Servings, r.Cost,
            decimal.Round(r.Cost / r.Servings, 4), r.WasteCost, r.EmployeeId, r.SiDocumentId, r.SiDocumentNumber, r.SaDocumentId, r.SaDocumentNumber, r.BatchId,
            r.BatchId is { } b ? batches.GetValueOrDefault(b) : null, r.Notes,
            [.. lines.Where(l => l.RunId == r.Id).OrderBy(l => names.GetValueOrDefault(l.ItemId), StringComparer.Ordinal)
                .Select(l => new ProductionRunLineItem(l.ItemId, names.GetValueOrDefault(l.ItemId), l.Planned, l.Consumed, l.Wasted, l.Rate, l.FromShared, l.VarianceReason))]))];
    }
}

internal sealed class GetProductionRunsHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetProductionRunsQuery, IReadOnlyList<ProductionRunSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionRunSummary>>> HandleAsync(GetProductionRunsQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionRun> runs = db.ProductionRuns.ApplyKitchenScope(kitchenContext);
        if (query.KitchenId is { } k)
        {
            runs = runs.Where(r => r.KitchenId == k);
        }

        if (query.LineId is { } l)
        {
            runs = runs.Where(r => r.LineId == l);
        }

        bool cost = CostVisibility.Visible(currentUser);
        return Result.Success<IReadOnlyList<ProductionRunSummary>>([.. (await RunReads.SummariesAsync(db, kitchenContext, stock, runs.OrderByDescending(r => r.EndAtUtc).Take(500), ct)).Select(r => CostVisibility.Redact(r, cost))]);
    }
}

internal sealed class GetProductionRunHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetProductionRunQuery, ProductionRunSummary>
{
    public async Task<Result<ProductionRunSummary>> HandleAsync(GetProductionRunQuery query, CancellationToken ct = default)
    {
        IReadOnlyList<ProductionRunSummary> rows = await RunReads.SummariesAsync(db, kitchenContext, stock, db.ProductionRuns.ApplyKitchenScope(kitchenContext).Where(r => r.Id == query.Id), ct);
        return rows.Count == 0 ? RunErrors.NotFound : CostVisibility.Redact(rows[0], CostVisibility.Visible(currentUser));
    }
}
