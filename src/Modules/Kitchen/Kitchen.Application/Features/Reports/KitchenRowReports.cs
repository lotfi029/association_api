using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Reports;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Endpoints;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Reports;

internal sealed class GetMealWasteReportValidator : KitchenReportValidator<GetMealWasteReportQuery>
{
    public GetMealWasteReportValidator() => this.ApplySortRules(q => q.Sort, KitchenReportSorts.MealWaste);
}

internal sealed class GetWriteOffReportValidator : KitchenReportValidator<GetWriteOffReportQuery>
{
    public GetWriteOffReportValidator() => this.ApplySortRules(q => q.Sort, KitchenReportSorts.WriteOffs);
}

internal sealed class GetReturnReportValidator : KitchenReportValidator<GetReturnReportQuery>
{
    public GetReturnReportValidator() => this.ApplySortRules(q => q.Sort, KitchenReportSorts.Returns);
}

internal sealed class GetStoreStockReportValidator : KitchenReportValidator<GetStoreStockReportQuery>
{
    public GetStoreStockReportValidator() => this.ApplySortRules(q => q.Sort, KitchenReportSorts.StoreStock.Keys);
}

internal sealed class GetExtraReportValidator : KitchenReportValidator<GetExtraReportQuery>
{
    public GetExtraReportValidator() => this.ApplySortRules(q => q.Sort, KitchenReportSorts.Extras);
}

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

    /// <summary>The page of row ids by the item's name, which only Inventory knows: <paramref name="rows"/> is every matching row,
    /// in the report's own order.</summary>
    public static async Task<PagedList<Guid>> PageByItemAsync(
        IKitchenStockPosting stock, IQueryable<ItemKey> rows, bool descending, IKitchenReportQuery q, CancellationToken ct)
    {
        List<ItemKey> keys = await rows.ToListAsync(ct);
        Dictionary<Guid, string> names = await ItemsAsync(stock, keys.Select(k => k.ItemId), ct);
        return keys.SortBy(k => names.GetValueOrDefault(k.ItemId), descending).Select(k => k.RowId).ToList().ToPagedList(q.Page, q.PageSize);
    }
}

internal sealed record ItemKey(Guid RowId, Guid ItemId);

/// <summary>FIX-K3 «هالك الوجبات» - Kitchen.Reports.View. Set-based: one paged join (waste × batch, both kitchen-scoped), then one
/// read each for lines and meals. The value is servings × the batch's unit cost, null without Costing.View.</summary>
internal sealed class GetMealWasteReportHandler(KitchenDbContext db, ICurrentUser currentUser)
    : IQueryHandler<GetMealWasteReportQuery, IReadOnlyList<MealWasteReportRow>>
{
    public async Task<Result<IReadOnlyList<MealWasteReportRow>>> HandleAsync(GetMealWasteReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        var query =
            from w in db.MealWaste.AsNoTracking()
            join b in db.MealBatches.AsNoTracking() on w.MealBatchId equals b.Id
            where (!narrow || onLines.Contains(b.ProductionLineId)) && (meal == null || b.MealId == meal)
                && (fromUtc == null || w.CreatedAtUtc >= fromUtc) && (toUtc == null || w.CreatedAtUtc < toUtc)
            select new { w, b };
        bool money = CostVisibility.Visible(currentUser);
        ReportSort? sort = KitchenReportSorts.Of(q.Sort, money);
        bool down = sort is { Descending: true };
        PagedList<Guid>? picked = null;
        if (sort is { Key: KitchenReportSorts.Value })
        {
            // The value takes the line's other costs: worked out for every matching row, then the page is loaded by id.
            var keys = await query.OrderByDescending(x => x.w.CreatedAtUtc).ThenBy(x => x.w.Id)
                .Select(x => new { x.w.Id, x.w.Quantity, x.b.UnitCost, BatchLine = x.b.ProductionLineId }).ToListAsync(ct);
            Dictionary<Guid, decimal> per = await Production.LineOtherCosts.PerProducedServingAsync(db, [.. keys.Select(k => k.BatchLine)], ct);
            picked = keys.SortBy(k => Value(k.UnitCost, per.GetValueOrDefault(k.BatchLine), k.Quantity), down).Select(k => k.Id).ToList().ToPagedList(q.Page, q.PageSize);
            Guid[] ids = [.. picked];
            query = query.Where(x => ids.Contains(x.w.Id));
        }

        var sorted = sort?.Key switch
        {
            "meal" => await query.OrderByNameAsync(
                x => x.b.MealId, db.Meals.Where(m => query.Select(x => x.b.MealId).Contains(m.Id)).Select(m => new SortName(m.Id, m.NameAr)), down, ct),
            "date" => query.OrderBySort(x => x.w.CreatedAtUtc, down),
            "batch" => query.OrderBySort(x => x.b.Number, down),
            "line" => query.OrderBySort(x => db.ProductionLines.Where(l => l.Id == x.w.ProductionLineId).Select(l => l.Number).FirstOrDefault(), down),
            "qty" => query.OrderBySort(x => x.w.Quantity, down),
            "reason" => query.OrderByWord(x => x.w.Reason, KitchenReportCsv.Word<MealWasteReason>(KitchenReportCsv.WasteReason), down),
            _ => null,
        };
        var ordered = (sorted?.ThenByDescending(x => x.w.CreatedAtUtc) ?? query.OrderByDescending(x => x.w.CreatedAtUtc)).ThenBy(x => x.w.Id)
            .Select(x => new
            {
                x.w.Id,
                x.w.Number,
                x.w.CreatedAtUtc,
                x.b.MealId,
                Batch = x.b.Number,
                LineId = x.w.ProductionLineId,
                x.w.Quantity,
                x.w.Reason,
                x.b.UnitCost,
                BatchLine = x.b.ProductionLineId,
                x.w.Notes,
            });
        var page = picked is null ? await ordered.ToPagedListAsync(q.Page, q.PageSize, ct) : picked.InOrder(await ordered.ToListAsync(ct), x => x.Id);

        Dictionary<Guid, string> lines = await RowReportNames.LinesAsync(db, page.Select(x => x.LineId), ct);
        Dictionary<Guid, string> meals = await ReportFilters.MealNamesAsync(db, page.Select(x => x.MealId), ct);
        // Owner (2026-12-03): a wasted meal is valued at its full cost - materials + the line's other costs per serving.
        Dictionary<Guid, decimal> otherPer = money ? await Production.LineOtherCosts.PerProducedServingAsync(db, [.. page.Select(x => x.BatchLine)], ct) : [];
        List<MealWasteReportRow> rows = [.. page.Select(x => new MealWasteReportRow(
            x.Id, x.Number, ReportFilters.LocalDate(x.CreatedAtUtc), x.MealId, meals.GetValueOrDefault(x.MealId),
            x.Batch, x.LineId is Guid l ? lines.GetValueOrDefault(l) : null, x.Quantity, x.Reason.ToString(),
            ReportFilters.Money(money, Value(x.UnitCost, otherPer.GetValueOrDefault(x.BatchLine), x.Quantity)), x.Notes))];
        return Result.Success<IReadOnlyList<MealWasteReportRow>>(new PagedList<MealWasteReportRow>(rows, page.TotalCount));
    }

    private static decimal? Value(decimal? unitCost, decimal otherPerServing, int quantity) =>
        Production.LineOtherCosts.BatchUnitCost(unitCost, otherPerServing) is { } cost ? decimal.Round(cost * quantity, 2) : null;
}

/// <summary>FIX-K3 «شطب المواد» - Kitchen.Reports.View. One paged join (write-off × line rows, the header kitchen-scoped); the meal
/// filter reads the write-off's production line (kitchen-scoped). Values null without Costing.View.</summary>
internal sealed class GetWriteOffReportHandler(KitchenDbContext db, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetWriteOffReportQuery, IReadOnlyList<WriteOffReportRow>>
{
    public async Task<Result<IReadOnlyList<WriteOffReportRow>>> HandleAsync(GetWriteOffReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        IQueryable<Guid> mealLines = db.ProductionLines.Where(l => l.MealId == meal).Select(l => l.Id);
        var query =
            from w in db.MaterialWriteOffs.AsNoTracking()
            join l in db.MaterialWriteOffLines.AsNoTracking() on w.Id equals l.WriteOffId
            where (!narrow || w.LineId != null && onLines.Contains(w.LineId.Value))
                && (meal == null || w.LineId != null && mealLines.Contains(w.LineId.Value))
                && (fromUtc == null || w.CreatedAtUtc >= fromUtc) && (toUtc == null || w.CreatedAtUtc < toUtc)
            select new { w, l };
        bool money = CostVisibility.Visible(currentUser);
        ReportSort? sort = KitchenReportSorts.Of(q.Sort, money);
        bool down = sort is { Descending: true };
        PagedList<Guid>? picked = null;
        if (sort is { Key: KitchenReportSorts.Item })
        {
            picked = await RowReportNames.PageByItemAsync(
                stock, query.OrderByDescending(x => x.w.CreatedAtUtc).ThenBy(x => x.w.Id).ThenBy(x => x.l.Id).Select(x => new ItemKey(x.l.Id, x.l.ItemId)), down, q, ct);
            Guid[] ids = [.. picked];
            query = query.Where(x => ids.Contains(x.l.Id));
        }

        var sorted = sort?.Key switch
        {
            "date" => query.OrderBySort(x => x.w.CreatedAtUtc, down),
            "line" => query.OrderBySort(x => db.ProductionLines.Where(p => p.Id == x.w.LineId).Select(p => p.Number).FirstOrDefault(), down),
            "reason" => query.OrderByWord(x => x.w.Reason, KitchenReportCsv.Word<MaterialWriteOffReason>(KitchenReportCsv.WriteOffReason), down),
            "status" => query.OrderByWord(x => x.w.Status, KitchenReportCsv.Word<DocumentStatus>(KitchenReportCsv.DocumentStatus), down),
            "qty" => query.OrderBySort(x => x.l.Qty, down),
            KitchenReportSorts.Value => query.OrderBySort(x => x.l.Value, down),
            _ => null,
        };
        var ordered = (sorted?.ThenByDescending(x => x.w.CreatedAtUtc) ?? query.OrderByDescending(x => x.w.CreatedAtUtc)).ThenBy(x => x.w.Id).ThenBy(x => x.l.Id)
            .Select(x => new
            {
                RowId = x.l.Id,
                x.w.Id,
                x.w.Number,
                x.w.CreatedAtUtc,
                x.w.LineId,
                x.w.Reason,
                x.w.Status,
                x.l.ItemId,
                x.l.Qty,
                x.l.Value,
                x.w.SaDocumentNumber,
            });
        var page = picked is null ? await ordered.ToPagedListAsync(q.Page, q.PageSize, ct) : picked.InOrder(await ordered.ToListAsync(ct), x => x.RowId);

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
internal sealed class GetReturnReportHandler(KitchenDbContext db, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetReturnReportQuery, IReadOnlyList<ReturnReportRow>>
{
    public async Task<Result<IReadOnlyList<ReturnReportRow>>> HandleAsync(GetReturnReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        IQueryable<Guid> mealLines = db.ProductionLines.Where(l => l.MealId == meal).Select(l => l.Id);
        var query =
            from r in db.KitchenReturns.AsNoTracking()
            join l in db.KitchenReturnLines.AsNoTracking() on r.Id equals l.ReturnId
            where (!narrow || r.LineId != null && onLines.Contains(r.LineId.Value))
                && (meal == null || r.LineId != null && mealLines.Contains(r.LineId.Value))
                && (fromUtc == null || r.CreatedAtUtc >= fromUtc) && (toUtc == null || r.CreatedAtUtc < toUtc)
            select new { r, l };
        bool money = CostVisibility.Visible(currentUser);
        ReportSort? sort = KitchenReportSorts.Of(q.Sort, money);
        bool down = sort is { Descending: true };
        PagedList<Guid>? picked = null;
        if (sort is { Key: KitchenReportSorts.Item })
        {
            picked = await RowReportNames.PageByItemAsync(
                stock, query.OrderByDescending(x => x.r.CreatedAtUtc).ThenBy(x => x.r.Id).ThenBy(x => x.l.Id).Select(x => new ItemKey(x.l.Id, x.l.ItemId)), down, q, ct);
            Guid[] ids = [.. picked];
            query = query.Where(x => ids.Contains(x.l.Id));
        }

        var sorted = sort?.Key switch
        {
            "date" => query.OrderBySort(x => x.r.CreatedAtUtc, down),
            "line" => query.OrderBySort(x => db.ProductionLines.Where(p => p.Id == x.r.LineId).Select(p => p.Number).FirstOrDefault(), down),
            "status" => query.OrderByWord(x => x.r.Status, KitchenReportCsv.Word<DocumentStatus>(KitchenReportCsv.DocumentStatus), down),
            "qty" => query.OrderBySort(x => x.l.Qty, down),
            KitchenReportSorts.Value => query.OrderBySort(x => x.l.Value, down),
            "doc" => query.OrderBySort(x => x.r.TransferDocumentNumber, down),
            _ => null,
        };
        var ordered = (sorted?.ThenByDescending(x => x.r.CreatedAtUtc) ?? query.OrderByDescending(x => x.r.CreatedAtUtc)).ThenBy(x => x.r.Id).ThenBy(x => x.l.Id)
            .Select(x => new
            {
                RowId = x.l.Id,
                x.r.Id,
                x.r.Number,
                x.r.CreatedAtUtc,
                x.r.LineId,
                x.r.Status,
                x.l.ItemId,
                x.l.Qty,
                x.l.Value,
                x.r.Reason,
                x.r.TransferDocumentNumber,
            });
        var page = picked is null ? await ordered.ToPagedListAsync(q.Page, q.PageSize, ct) : picked.InOrder(await ordered.ToListAsync(ct), x => x.RowId);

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
            .Where(w => q.WarehouseId == null || w.WarehouseId == q.WarehouseId).OrderBy(w => w.SortOrder).ThenBy(w => w.WarehouseId).Select(w => w.WarehouseId).ToListAsync(ct);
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
        // An item held by several stores keeps the stores' own order (the sort is stable), so every row has one place.
        List<StoreStockReportRow> rows = [.. raw
            .Select(r => new StoreStockReportRow(
                r.StoreName, r.ItemId, items.GetValueOrDefault(r.ItemId), r.Balance?.Qty ?? 0, ReportFilters.Money(money, r.Balance?.Rate ?? 0),
                ReportFilters.Money(money, r.Balance?.Value ?? 0), r.Attributed, Math.Max(0, (r.Balance?.Qty ?? 0) - r.Attributed)))
            .Where(r => r.Qty != 0 || r.Attributed != 0)
            .OrderBy(r => r.ItemNameAr, StringComparer.Ordinal).ThenBy(r => r.ItemId)];
        return Result.Success<IReadOnlyList<StoreStockReportRow>>(rows.Sort(KitchenReportSorts.StoreStock, q.Sort).ToPagedList(q.Page, q.PageSize));
    }
}

/// <summary>FIX-K3 «المواد الإضافية» - Kitchen.Reports.View. One paged query (extras, kitchen-scoped), then one read each for
/// lines, meals and items. The estimated value is null without Costing.View (the extras screen uses the same rule).</summary>
internal sealed class GetExtraReportHandler(KitchenDbContext db, IKitchenStockPosting stock, ICurrentUser currentUser)
    : IQueryHandler<GetExtraReportQuery, IReadOnlyList<ExtraReportRow>>
{
    public async Task<Result<IReadOnlyList<ExtraReportRow>>> HandleAsync(GetExtraReportQuery q, CancellationToken ct = default)
    {
        (DateTime? fromUtc, DateTime? toUtc) = RowReportNames.Window(q);
        Guid? meal = q.MealId;
        (bool narrow, IQueryable<Guid> onLines) = ReportFilters.LineIds(db, q.FundId, q.WarehouseId);
        IQueryable<ProductionExtra> query = db.ProductionExtras.AsNoTracking()
            .Where(e => (!narrow || onLines.Contains(e.ProductionLineId)) && (meal == null || e.MealId == meal)
                && (fromUtc == null || e.RequestedAtUtc >= fromUtc) && (toUtc == null || e.RequestedAtUtc < toUtc));
        bool money = CostVisibility.Visible(currentUser);
        ReportSort? sort = KitchenReportSorts.Of(q.Sort, money);
        bool down = sort is { Descending: true };
        PagedList<Guid>? picked = null;
        if (sort is { Key: KitchenReportSorts.Item })
        {
            picked = await RowReportNames.PageByItemAsync(
                stock, query.OrderByDescending(e => e.RequestedAtUtc).ThenBy(e => e.Id).Select(e => new ItemKey(e.Id, e.ProductId)), down, q, ct);
            Guid[] ids = [.. picked];
            query = query.Where(e => ids.Contains(e.Id));
        }

        IOrderedQueryable<ProductionExtra>? sorted = sort?.Key switch
        {
            "date" => query.OrderBySort(e => e.RequestedAtUtc, down),
            "line" => query.OrderBySort(e => db.ProductionLines.Where(l => l.Id == e.ProductionLineId).Select(l => l.Number).FirstOrDefault(), down),
            "meal" => await query.OrderByNameAsync(
                e => e.MealId, db.Meals.Where(m => query.Select(e => e.MealId).Contains(m.Id)).Select(m => new SortName(m.Id, m.NameAr)), down, ct),
            "kind" => query.OrderByWord(e => e.Kind, KitchenReportCsv.Word<ExtraKind>(KitchenReportCsv.ExtraKind), down),
            "qty" => query.OrderBySort(e => e.Quantity, down),
            "reason" => query.OrderByWord(e => e.ReasonCategory, KitchenReportCsv.Word<ExtraReason>(KitchenReportCsv.ExtraReason), down),
            "charge" => query.OrderByWord(e => e.Charge, KitchenReportCsv.Word<ExtraCharge>(KitchenReportCsv.ExtraCharge), down),
            "status" => query.OrderByWord(e => e.Status, KitchenReportCsv.Word<ExtraStatus>(KitchenReportCsv.ExtraStatus), down),
            KitchenReportSorts.Value => query.OrderBySort(e => e.EstimatedValue, down),
            _ => null,
        };
        var ordered = (sorted?.ThenByDescending(e => e.RequestedAtUtc) ?? query.OrderByDescending(e => e.RequestedAtUtc)).ThenBy(e => e.Id)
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
            });
        var page = picked is null ? await ordered.ToPagedListAsync(q.Page, q.PageSize, ct) : picked.InOrder(await ordered.ToListAsync(ct), x => x.Id);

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
