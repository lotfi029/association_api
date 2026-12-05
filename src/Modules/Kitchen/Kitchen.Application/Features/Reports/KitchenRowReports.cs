using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetMealWasteReportValidator : KitchenReportValidator<GetMealWasteReportQuery>;

internal sealed class GetWriteOffReportValidator : KitchenReportValidator<GetWriteOffReportQuery>;

internal sealed class GetReturnReportValidator : KitchenReportValidator<GetReturnReportQuery>;

internal sealed class GetStoreStockReportValidator : KitchenReportValidator<GetStoreStockReportQuery>;

internal sealed class GetExtraReportValidator : KitchenReportValidator<GetExtraReportQuery>;

/// <summary>FIX-K3: the shared pieces of the five row reports - the organisation-local date window as UTC bounds, and the names
/// (lines, meals, items) read once per page, never per row.</summary>
internal static class RowReportNames
{
    public static (DateTime? FromUtc, DateTime? ToUtc) Window(IKitchenReportQuery q) =>
        (q.From is { } f ? OrganizationCalendar.LocalDayStartUtc(f) : null, q.To is { } t ? OrganizationCalendar.LocalDayStartUtc(t.AddDays(1)) : null);

    public static async Task<Dictionary<Guid, string>> LinesAsync(KitchenDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        List<Guid> list = [.. ids.Where(i => i != null).Select(i => i!.Value).Distinct()];
        return list.Count == 0 ? [] : await db.ProductionLines.AsNoTracking().Where(l => list.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, l => l.Number, ct);
    }

    public static async Task<Dictionary<Guid, string>> ItemsAsync(IKitchenStockPosting stock, IEnumerable<Guid> ids, CancellationToken ct)
    {
        Guid[] list = [.. ids.Distinct()];
        return list.Length == 0 ? [] : (await stock.GetItemsAsync(list, ct)).ToDictionary(i => i.ItemId, i => i.NameAr);
    }
}

/// <summary>FIX-K3 «هالك الوجبات» - Kitchen.Reports.View. Set-based: one paged join (waste × batch, both kitchen-scoped), then one
/// read each for lines and meals. The value is servings × the batch's unit cost, null without Costing.View.</summary>
internal sealed class GetMealWasteReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser)
    : IQueryHandler<GetMealWasteReportQuery, IReadOnlyList<MealWasteReportRow>>
{
    public async Task<Result<IReadOnlyList<MealWasteReportRow>>> HandleAsync(GetMealWasteReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        var query =
            from w in db.MealWaste.ApplyKitchenScope(kitchenContext).AsNoTracking()
            join b in db.MealBatches.ApplyKitchenScope(kitchenContext).AsNoTracking() on w.MealBatchId equals b.Id
            where (!narrow || onLines.Contains(b.ProductionLineId)) && (meal == null || b.MealId == meal)
                && (fromUtc == null || w.CreatedAtUtc >= fromUtc) && (toUtc == null || w.CreatedAtUtc < toUtc)
            orderby w.CreatedAtUtc descending, w.Id
            select new { w.Id, w.Number, w.CreatedAtUtc, b.MealId, Batch = b.Number, LineId = w.ProductionLineId, w.Quantity, w.Reason, b.UnitCost, BatchLine = b.ProductionLineId, w.Notes };
        var page = await query.ToPagedListAsync(q.Page, q.PageSize, ct);

        bool money = CostVisibility.Visible(currentUser);
        Dictionary<Guid, string> lines = await RowReportNames.LinesAsync(db, page.Select(x => x.LineId), ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, page.Select(x => x.MealId), ct);
        // Owner (2026-12-03): a wasted meal is valued at its full cost - materials + the line's other costs per serving.
        Dictionary<Guid, decimal> otherPer = money ? await Production.LineOtherCosts.PerProducedServingAsync(db, [.. page.Select(x => x.BatchLine)], ct) : [];
        List<MealWasteReportRow> rows = [.. page.Select(x => new MealWasteReportRow(
            x.Id, x.Number, ReportFilters.LocalDate(x.CreatedAtUtc), x.MealId, meals.GetValueOrDefault(x.MealId),
            x.Batch, x.LineId is Guid l ? lines.GetValueOrDefault(l) : null, x.Quantity, x.Reason.ToString(),
            ReportFilters.Money(money, Production.LineOtherCosts.BatchUnitCost(x.UnitCost, otherPer.GetValueOrDefault(x.BatchLine)) is decimal c ? decimal.Round(c * x.Quantity, 2) : null), x.Notes))];
        return Result.Success<IReadOnlyList<MealWasteReportRow>>(new PagedList<MealWasteReportRow>(rows, page.TotalCount));
    }
}

/// <summary>FIX-K3 «شطب المواد» - Kitchen.Reports.View. One paged join (write-off × line rows, the header kitchen-scoped); the meal
/// filter reads the write-off's production line (kitchen-scoped). Values null without Costing.View.</summary>
internal sealed class GetWriteOffReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetWriteOffReportQuery, IReadOnlyList<WriteOffReportRow>>
{
    public async Task<Result<IReadOnlyList<WriteOffReportRow>>> HandleAsync(GetWriteOffReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        IQueryable<Guid> mealLines = db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.MealId == meal).Select(l => l.Id);
        var query =
            from w in db.MaterialWriteOffs.ApplyKitchenScope(kitchenContext).AsNoTracking()
            join l in db.MaterialWriteOffLines.AsNoTracking() on w.Id equals l.WriteOffId
            where (!narrow || w.LineId != null && onLines.Contains(w.LineId.Value))
                && (meal == null || w.LineId != null && mealLines.Contains(w.LineId.Value))
                && (fromUtc == null || w.CreatedAtUtc >= fromUtc) && (toUtc == null || w.CreatedAtUtc < toUtc)
            orderby w.CreatedAtUtc descending, w.Id, l.Id
            select new { w.Id, w.Number, w.CreatedAtUtc, w.LineId, w.Reason, w.Status, l.ItemId, l.Qty, l.Value, w.SaDocumentNumber };
        var page = await query.ToPagedListAsync(q.Page, q.PageSize, ct);

        bool money = CostVisibility.Visible(currentUser);
        Dictionary<Guid, string> lines = await RowReportNames.LinesAsync(db, page.Select(x => x.LineId), ct);
        Dictionary<Guid, string> items = await RowReportNames.ItemsAsync(stock, page.Select(x => x.ItemId), ct);
        List<WriteOffReportRow> rows = [.. page.Select(x => new WriteOffReportRow(
            x.Id, x.Number, ReportFilters.LocalDate(x.CreatedAtUtc),
            x.LineId is Guid l ? lines.GetValueOrDefault(l) : null, x.Reason.ToString(), x.Status.ToString(), x.ItemId, items.GetValueOrDefault(x.ItemId), x.Qty,
            ReportFilters.Money(money, x.Value), x.SaDocumentNumber))];
        return Result.Success<IReadOnlyList<WriteOffReportRow>>(new PagedList<WriteOffReportRow>(rows, page.TotalCount));
    }
}

/// <summary>FIX-K3 «المرتجعات» - Kitchen.Reports.View. One paged join (return × line rows, the header kitchen-scoped). Values null
/// without Costing.View.</summary>
internal sealed class GetReturnReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetReturnReportQuery, IReadOnlyList<ReturnReportRow>>
{
    public async Task<Result<IReadOnlyList<ReturnReportRow>>> HandleAsync(GetReturnReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        IQueryable<Guid> mealLines = db.ProductionLines.ApplyKitchenScope(kitchenContext).Where(l => l.MealId == meal).Select(l => l.Id);
        var query =
            from r in db.KitchenReturns.ApplyKitchenScope(kitchenContext).AsNoTracking()
            join l in db.KitchenReturnLines.AsNoTracking() on r.Id equals l.ReturnId
            where (!narrow || r.LineId != null && onLines.Contains(r.LineId.Value))
                && (meal == null || r.LineId != null && mealLines.Contains(r.LineId.Value))
                && (fromUtc == null || r.CreatedAtUtc >= fromUtc) && (toUtc == null || r.CreatedAtUtc < toUtc)
            orderby r.CreatedAtUtc descending, r.Id, l.Id
            select new { r.Id, r.Number, r.CreatedAtUtc, r.LineId, r.Status, l.ItemId, l.Qty, l.Value, r.Reason, r.TransferDocumentNumber };
        var page = await query.ToPagedListAsync(q.Page, q.PageSize, ct);

        bool money = CostVisibility.Visible(currentUser);
        Dictionary<Guid, string> lines = await RowReportNames.LinesAsync(db, page.Select(x => x.LineId), ct);
        Dictionary<Guid, string> items = await RowReportNames.ItemsAsync(stock, page.Select(x => x.ItemId), ct);
        List<ReturnReportRow> rows = [.. page.Select(x => new ReturnReportRow(
            x.Id, x.Number, ReportFilters.LocalDate(x.CreatedAtUtc),
            x.LineId is Guid l ? lines.GetValueOrDefault(l) : null, x.Status.ToString(), x.ItemId, items.GetValueOrDefault(x.ItemId), x.Qty,
            ReportFilters.Money(money, x.Value), x.Reason, x.TransferDocumentNumber))];
        return Result.Success<IReadOnlyList<ReturnReportRow>>(new PagedList<ReturnReportRow>(rows, page.TotalCount));
    }
}

/// <summary>FIX-K3 «مخزون مخزن المطبخ» - Kitchen.Reports.View. The `/api/kitchen/store` figures (balance, rate and value from the
/// Inventory contract, attributed to lines from <see cref="LineMaterials.AttributedAsync"/>, shared = balance − attributed) for
/// every kitchen warehouse (KL-A6). One balance read and one attribution read per warehouse, never per item. Rate and value null without Costing.View.</summary>
internal sealed class GetStoreStockReportHandler(
    KitchenDbContext db, IKitchenStockPosting stock, IWarehouseDirectory warehouses, ICurrentUser currentUser)
    : IQueryHandler<GetStoreStockReportQuery, IReadOnlyList<StoreStockReportRow>>
{
    public async Task<Result<IReadOnlyList<StoreStockReportRow>>> HandleAsync(GetStoreStockReportQuery q, CancellationToken ct = default)
    {
        bool money = CostVisibility.Visible(currentUser);
        List<(string? StoreName, KitchenStoreBalance? Balance, Guid ItemId, decimal Attributed)> raw = [];
        // KL-A6: one row set per kitchen warehouse («مخازن المطبخ»), or the one the filter names.
        List<Guid> listed = await db.KitchenWarehouses.AsNoTracking()
            .Where(w => q.WarehouseId == null || w.WarehouseId == q.WarehouseId).OrderBy(w => w.SortOrder).Select(w => w.WarehouseId).ToListAsync(ct);
        Dictionary<Guid, string> names = listed.Count == 0 ? []
            : (await warehouses.GetAllAsync("All", ct)).Where(w => listed.Contains(w.Id)).ToDictionary(w => w.Id, w => w.NameAr);
        foreach (Guid warehouseId in listed)
        {
            IReadOnlyList<KitchenStoreBalance> balances = await stock.GetStoreBalancesAsync(warehouseId, null, ct);
            Dictionary<Guid, decimal> attributed = await LineMaterials.AttributedAsync(db, warehouseId, ct);
            var byItem = balances.ToDictionary(b => b.ItemId);
            foreach (Guid item in byItem.Keys.Union(attributed.Keys))
            {
                raw.Add((names.GetValueOrDefault(warehouseId), byItem.GetValueOrDefault(item), item, attributed.GetValueOrDefault(item)));
            }
        }

        Dictionary<Guid, string> items = await RowReportNames.ItemsAsync(stock, raw.Select(r => r.ItemId), ct);
        List<StoreStockReportRow> rows = [.. raw
            .Select(r => new StoreStockReportRow(
                r.StoreName, r.ItemId, items.GetValueOrDefault(r.ItemId), r.Balance?.Qty ?? 0, ReportFilters.Money(money, r.Balance?.Rate ?? 0),
                ReportFilters.Money(money, r.Balance?.Value ?? 0), r.Attributed, Math.Max(0, (r.Balance?.Qty ?? 0) - r.Attributed)))
            .Where(r => r.Qty != 0 || r.Attributed != 0)
            .OrderBy(r => r.ItemNameAr, StringComparer.Ordinal).ThenBy(r => r.ItemId)];
        return Result.Success<IReadOnlyList<StoreStockReportRow>>(rows.ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>FIX-K3 «المواد الإضافية» - Kitchen.Reports.View. One paged query (extras, kitchen-scoped), then one read each for
/// lines, meals and items. The estimated value is null without Costing.View (the extras screen uses the same rule).</summary>
internal sealed class GetExtraReportHandler(KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetExtraReportQuery, IReadOnlyList<ExtraReportRow>>
{
    public async Task<Result<IReadOnlyList<ExtraReportRow>>> HandleAsync(GetExtraReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        var page = await db.ProductionExtras.ApplyKitchenScope(kitchenContext).AsNoTracking()
            .Where(e => (!narrow || onLines.Contains(e.ProductionLineId)) && (meal == null || e.MealId == meal)
                && (fromUtc == null || e.RequestedAtUtc >= fromUtc) && (toUtc == null || e.RequestedAtUtc < toUtc))
            .OrderByDescending(e => e.RequestedAtUtc).ThenBy(e => e.Id)
            .Select(e => new
            {
                e.Id,
                e.Number,
                e.RequestedAtUtc,
                e.ProductionLineId,
                e.MealId,
                e.ProductId,
                e.Kind,
                e.Quantity,
                e.ReasonCategory,
                e.Charge,
                e.Status,
                e.EstimatedValue,
            })
            .ToPagedListAsync(q.Page, q.PageSize, ct);

        bool money = CostVisibility.Visible(currentUser);
        Dictionary<Guid, string> lines = await RowReportNames.LinesAsync(db, page.Select(x => (Guid?)x.ProductionLineId), ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, page.Select(x => x.MealId), ct);
        Dictionary<Guid, string> items = await RowReportNames.ItemsAsync(stock, page.Select(x => x.ProductId), ct);
        List<ExtraReportRow> rows = [.. page.Select(x => new ExtraReportRow(
            x.Id, x.Number, ReportFilters.LocalDate(x.RequestedAtUtc), lines.GetValueOrDefault(x.ProductionLineId),
            x.MealId, meals.GetValueOrDefault(x.MealId), x.ProductId, items.GetValueOrDefault(x.ProductId), x.Kind.ToString(), x.Quantity, x.ReasonCategory.ToString(),
            x.Charge.ToString(), x.Status.ToString(), ReportFilters.Money(money, x.EstimatedValue)))];
        return Result.Success<IReadOnlyList<ExtraReportRow>>(new PagedList<ExtraReportRow>(rows, page.TotalCount));
    }
}
