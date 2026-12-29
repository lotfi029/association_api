using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Application.Features.Lendings;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Documents;
using Inventory.Domain.Enums;
using Inventory.Domain.Items;
using Inventory.Domain.Lending;
using Inventory.Domain.Purchasing;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Discovery;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Reports;

// INV3 P5 (plan §P5): the stock reports and the dashboard. Every read of the ledger, the balances and the documents goes
// through ApplyWarehouseScope. Grouping happens in memory after a set-based read (the K10/N9 EF-translation lesson: never
// order or group a projection into a bespoke record inside the query).

internal static class ReportPaging
{
    public const int DefaultPageSize = 50;

    public static (int Skip, int Take) Of(int? page, int? pageSize, bool export) =>
        export ? (0, int.MaxValue) : (Math.Max(page ?? 0, 0) * Math.Clamp(pageSize ?? DefaultPageSize, 1, OptionalPaging.MaxPageSize),
            Math.Clamp(pageSize ?? DefaultPageSize, 1, OptionalPaging.MaxPageSize));

    public static PagedList<T> Page<T>(IReadOnlyList<T> all, int? page, int? pageSize, bool export)
    {
        (int skip, int take) = Of(page, pageSize, export);
        return new PagedList<T>([.. all.Skip(skip).Take(take)], all.Count);
    }
}

/// <summary>What each column title of the web's registry sorts by: the value it shows, "—" being none.</summary>
internal static class StockReportSorts
{
    private const string BelowMinimum = "تحت الحد";

    /// <summary>The ledger sorts by its date only: each row carries the balance after it.</summary>
    public static readonly string[] Ledger = ["date"];

    public static readonly SortColumns<StockBalanceRow> Balance = new()
    {
        ["name"] = r => r.NameAr,
        ["qty"] = r => r.Qty,
        ["unit"] = r => r.StockUomNameAr,
        ["rate"] = r => r.Rate,
        ["value"] = r => r.Value,
        ["min"] = r => r.MinQty,
        ["below"] = r => r.BelowMinimum ? BelowMinimum : null,
    };

    public static readonly SortColumns<LowStockRow> LowStock = new()
    {
        ["item"] = r => r.ItemNameAr,
        ["warehouse"] = r => r.WarehouseNameAr,
        ["qty"] = r => r.Qty,
        ["min"] = r => r.MinQty,
        ["shortfall"] = r => r.Shortfall,
        ["state"] = r => r.Qty <= 0 ? "نفد" : BelowMinimum,
    };

    public static readonly SortColumns<IssuesByFamilyRow> Issues = new()
    {
        ["family"] = r => r.FamilyNameAr,
        ["documents"] = r => r.Documents,
        ["qty"] = r => r.Qty,
        ["value"] = r => r.Value,
    };

    public static readonly SortColumns<ReceiptsBySupplierRow> Receipts = new()
    {
        ["supplier"] = r => r.SupplierNameAr,
        ["kind"] = r => r.KindAr,
        ["documents"] = r => r.Documents,
        ["qty"] = r => r.Qty,
        ["value"] = r => r.Value,
    };
}

internal sealed class GetStockLedgerValidator : AbstractValidator<GetStockLedgerQuery>
{
    public GetStockLedgerValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        this.ApplyDateRangeRules(q => q.From, q => q.To);
        RuleFor(q => q.VoucherType).Must(v => v is null || EnumInput.TryParseDefined<VoucherType>(v, out _)).WithMessage("نوع الحركة غير صالح.");
        this.ApplySortRules(q => q.Sort, StockReportSorts.Ledger);
    }
}

internal sealed class GetStockLedgerHandler(InventoryDbContext db, IWarehouseContext warehouses, ICurrentUser user)
    : IQueryHandler<GetStockLedgerQuery, StockLedgerReport>
{
    public async Task<Result<StockLedgerReport>> HandleAsync(GetStockLedgerQuery q, CancellationToken ct = default)
    {
        IQueryable<StockLedgerEntry> rows = db.StockLedgerEntries.AsNoTracking().ApplyWarehouseScope(warehouses);
        if (q.ItemId is { } item)
        {
            rows = rows.Where(e => e.ItemId == item);
        }

        if (q.TemplateId is { } template)
        {
            // ITEM-ATTR: the item with attributes holds stock of its own too.
            rows = rows.Where(e => db.Items.Any(i => i.Id == e.ItemId && (i.VariantOfId == template || i.Id == template)));
        }

        if (q.WarehouseId is { } wh)
        {
            rows = rows.Where(e => e.WarehouseId == wh);
        }

        if (q.VoucherType is not null && EnumInput.TryParseDefined(q.VoucherType, out VoucherType type))
        {
            rows = rows.Where(e => e.VoucherType == type);
        }

        decimal? openingQty = null, openingValue = null;
        if (q.From is { } from)
        {
            var opening = await rows.Where(e => e.PostingDate < from)
                .GroupBy(e => 1).Select(g => new { Qty = g.Sum(e => e.ActualQty), Value = g.Sum(e => e.StockValueDifference) }).FirstOrDefaultAsync(ct);
            (openingQty, openingValue) = (opening?.Qty ?? 0, opening?.Value ?? 0);
            // INV3-UA (U11): a template's opening quantity is shown only when all its variants share one stock unit.
            if (q.ItemId is null && q.TemplateId is { } family
                && await db.Items.Where(i => i.VariantOfId == family || i.Id == family).Select(i => i.StockUomId).Distinct().CountAsync(ct) > 1)
            {
                openingQty = null;
            }
            rows = rows.Where(e => e.PostingDate >= from);
        }

        if (q.To is { } to)
        {
            rows = rows.Where(e => e.PostingDate <= to);
        }

        int total = await rows.CountAsync(ct);
        (int skip, int take) = ReportPaging.Of(q.Page, q.PageSize, q.Export);
        IOrderedQueryable<StockLedgerEntry> ordered = ReportSort.Parse(q.Sort) is { Descending: true }
            ? rows.OrderByDescending(e => e.PostingDate).ThenByDescending(e => e.CreatedAtUtc).ThenByDescending(e => e.Id)
            : rows.OrderBy(e => e.PostingDate).ThenBy(e => e.CreatedAtUtc).ThenBy(e => e.Id);
        List<StockLedgerEntry> page = await ordered.Skip(skip).Take(take).ToListAsync(ct);
        Guid[] itemIds = [.. page.Select(e => e.ItemId).Distinct()];
        Guid[] whIds = [.. page.Select(e => e.WarehouseId).Distinct()];
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new { i.Code, i.NameAr }, ct);
        Dictionary<Guid, string> whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);
        bool prices = Documents.StockPrices.Shown(user);
        return new StockLedgerReport(openingQty, prices ? openingValue : null, total, [.. page.Select(e => new StockLedgerRow(
            e.Id, e.PostingDate, e.VoucherType.ToString(), InventoryDocumentText.VoucherAr(e.VoucherType), e.VoucherId, e.VoucherNo, e.ItemId,
            items.GetValueOrDefault(e.ItemId)?.Code ?? "—", items.GetValueOrDefault(e.ItemId)?.NameAr ?? "—", e.WarehouseId, whs.GetValueOrDefault(e.WarehouseId, "—"),
            e.ActualQty, prices ? e.IncomingRate : null, prices ? e.ValuationRate : null, prices ? e.StockValueDifference : null, e.QtyAfter,
            prices ? e.StockValueAfter : null, e.IsReversal))]);
    }
}

internal sealed class GetStockBalanceValidator : AbstractValidator<GetStockBalanceQuery>
{
    public static readonly string[] GroupBys = ["item", "template", "group", "warehouse"];

    public GetStockBalanceValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.GroupBy).Must(g => g is null || GroupBys.Contains(g, StringComparer.OrdinalIgnoreCase)).WithMessage("التجميع: item أو template أو group أو warehouse.");
        RuleFor(q => q.AsOf).Must(d => d is null || d.Value.Year is >= 2000 and <= 2100).WithMessage("التاريخ خارج النطاق.");
        RuleFor(q => q.ItemIds).Must(ids => ids is null || ids.Count <= 200).WithMessage("حد الأصناف في الطلب 200.");
        this.ApplySortRules(q => q.Sort, StockReportSorts.Balance.Keys);
    }
}

/// <summary>The balance report: per (item, warehouse) from <c>StockBalances</c> (as of today) or Σ the ledger up to <c>asOf</c>,
/// narrowed by warehouse, item group (with its sub-groups) and "below minimum", then grouped.</summary>
internal sealed class GetStockBalanceHandler(InventoryDbContext db, IWarehouseContext warehouses, TimeProvider time, ICurrentUser user)
    : IQueryHandler<GetStockBalanceQuery, StockBalanceReport>
{
    public async Task<Result<StockBalanceReport>> HandleAsync(GetStockBalanceQuery q, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(time);
        DateOnly asOf = q.AsOf ?? today;
        string groupBy = (q.GroupBy ?? "item").ToLowerInvariant();
        List<(Guid ItemId, Guid WarehouseId, decimal Qty, decimal Value)> keys;
        if (asOf >= today)
        {
            IQueryable<StockBalance> b = db.StockBalances.AsNoTracking().ApplyWarehouseScope(warehouses);
            if (q.WarehouseId is { } w)
            {
                b = b.Where(x => x.WarehouseId == w);
            }

            keys = [.. (await b.Select(x => new { x.ItemId, x.WarehouseId, x.ActualQty, x.StockValue }).ToListAsync(ct))
                .Select(x => (x.ItemId, x.WarehouseId, x.ActualQty, x.StockValue))];
        }
        else
        {
            IQueryable<StockLedgerEntry> l = db.StockLedgerEntries.AsNoTracking().ApplyWarehouseScope(warehouses).Where(e => e.PostingDate <= asOf);
            if (q.WarehouseId is { } w)
            {
                l = l.Where(x => x.WarehouseId == w);
            }

            keys = [.. (await l.GroupBy(e => new { e.ItemId, e.WarehouseId })
                    .Select(g => new { g.Key.ItemId, g.Key.WarehouseId, Qty = g.Sum(e => e.ActualQty), Value = g.Sum(e => e.StockValueDifference) }).ToListAsync(ct))
                .Select(x => (x.ItemId, x.WarehouseId, x.Qty, x.Value))];
        }

        if (await Categories.CategoryTree.FilterIdsAsync(db, q.GroupId, true, ct) is { } groups)
        {
            HashSet<Guid> inGroup = [.. await db.Items.Where(i => groups.Contains(i.ItemGroupId)).Select(i => i.Id).ToListAsync(ct)];
            keys = [.. keys.Where(k => inGroup.Contains(k.ItemId))];
        }

        // INV3-W AF-10: the item list's column and the item page read the balances of named items (a template = its variants).
        if (q.ItemIds is { Count: > 0 } wanted)
        {
            Guid[] ids = [.. wanted.Distinct()];
            HashSet<Guid> named = [.. await db.Items.Where(i => ids.Contains(i.Id) || i.VariantOfId != null && ids.Contains(i.VariantOfId.Value))
                .Select(i => i.Id).ToListAsync(ct)];
            keys = [.. keys.Where(k => named.Contains(k.ItemId))];
        }

        Guid[] itemIds = [.. keys.Select(k => k.ItemId).Distinct()];
        var levels = (await db.ItemReorderLevels.AsNoTracking().Where(r => itemIds.Contains(r.ItemId)).Select(r => new { r.ItemId, r.WarehouseId, r.MinQty }).ToListAsync(ct))
            .ToDictionary(r => (r.ItemId, r.WarehouseId), r => r.MinQty);
        bool Below((Guid ItemId, Guid WarehouseId, decimal Qty, decimal Value) k) => levels.TryGetValue((k.ItemId, k.WarehouseId), out decimal min) && k.Qty < min;
        if (q.BelowMinimum)
        {
            keys = [.. keys.Where(Below)];
        }

        keys = [.. keys.Where(k => k.Qty != 0 || k.Value != 0 || Below(k))];
        var items = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => new { i.Code, i.NameAr, i.VariantOfId, i.ItemGroupId, i.StockUomId }, ct);
        Guid[] unitIds = [.. items.Values.Select(i => i.StockUomId).Distinct()];
        Dictionary<Guid, string> unitNames = await db.UnitsOfMeasure.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NameAr, ct);
        // INV3-UA (U11): a template row - and any row of named items (the item list and item page) - sums one stock unit only;
        // a warehouse or group total with no item filter keeps one row per key (its quantity already mixes items).
        bool splitByUnit = groupBy is "item" or "template" || q.ItemIds is { Count: > 0 };
        Guid[] lookupIds = [.. items.Values.Where(i => i.VariantOfId != null).Select(i => i.VariantOfId!.Value).Distinct()];
        var templates = await db.Items.AsNoTracking().Where(i => lookupIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new { i.Code, i.NameAr }, ct);
        Guid[] groupIds = [.. items.Values.Select(i => i.ItemGroupId).Distinct()];
        Dictionary<Guid, string> groupNames = await db.ItemGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.NameAr, ct);
        Guid[] whIds = [.. keys.Select(k => k.WarehouseId).Distinct()];
        var whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => new { w.Code, w.NameAr }, ct);

        (Guid Id, string? Code, string Name) KeyOf((Guid ItemId, Guid WarehouseId, decimal Qty, decimal Value) k)
        {
            var i = items[k.ItemId];
            return groupBy switch
            {
                "template" => i.VariantOfId is { } t ? (t, templates.GetValueOrDefault(t)?.Code, templates.GetValueOrDefault(t)?.NameAr ?? "—") : (k.ItemId, i.Code, i.NameAr),
                "group" => (i.ItemGroupId, null, groupNames.GetValueOrDefault(i.ItemGroupId, "—")),
                "warehouse" => (k.WarehouseId, whs.GetValueOrDefault(k.WarehouseId)?.Code, whs.GetValueOrDefault(k.WarehouseId)?.NameAr ?? "—"),
                _ => (k.ItemId, i.Code, i.NameAr),
            };
        }

        // association_docs#249: hidden before the sort, so the order says nothing about the values either.
        bool prices = Documents.StockPrices.Shown(user);
        List<StockBalanceRow> rows = [.. keys.GroupBy(k => (Key: KeyOf(k), Unit: splitByUnit ? items[k.ItemId].StockUomId : Guid.Empty)).Select(g =>
        {
            decimal qty = g.Sum(k => k.Qty), value = g.Sum(k => k.Value);
            decimal? min = groupBy == "item" && g.Any(k => levels.ContainsKey((k.ItemId, k.WarehouseId)))
                ? g.Sum(k => levels.GetValueOrDefault((k.ItemId, k.WarehouseId))) : null;
            List<Guid> units = [.. g.Select(k => items[k.ItemId].StockUomId).Distinct()];
            Guid? unit = units.Count == 1 ? units[0] : null;
            return new StockBalanceRow(g.Key.Key.Id, g.Key.Key.Code, g.Key.Key.Name, qty, prices ? value : null,
                prices && qty != 0 ? MovingAverage.Round(value / qty, MovingAverage.RateScale) : null, min, groupBy == "item" && g.Any(Below),
                unit, unit is { } u ? unitNames.GetValueOrDefault(u) : null);
        }).OrderBy(r => r.Code ?? r.NameAr).ThenBy(r => r.StockUomNameAr, StringComparer.Ordinal).ThenBy(r => r.Id)];
        PagedList<StockBalanceRow> page = ReportPaging.Page(rows.Sort(StockReportSorts.Balance, q.Sort), q.Page, q.PageSize, q.Export);
        return new StockBalanceReport(asOf, groupBy, prices ? rows.Sum(r => r.Value) : null, rows.Count, page);
    }
}

internal sealed class GetLowStockValidator : AbstractValidator<GetLowStockQuery>
{
    public GetLowStockValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        RuleFor(q => q.ItemIds).Must(ids => ids is null || ids.Count <= 200).WithMessage("حد الأصناف في الطلب 200.");
        this.ApplySortRules(q => q.Sort, StockReportSorts.LowStock.Keys);
    }
}

/// <summary>Every (item, warehouse) with a reorder level whose balance is below its minimum, in the caller's warehouses.</summary>
internal sealed class GetLowStockHandler(InventoryDbContext db, IWarehouseContext warehouses) : IQueryHandler<GetLowStockQuery, IReadOnlyList<LowStockRow>>
{
    public async Task<Result<IReadOnlyList<LowStockRow>>> HandleAsync(GetLowStockQuery q, CancellationToken ct = default)
    {
        List<LowStockRow> rows = await LowStock.RowsAsync(db, warehouses, q.WarehouseId, ct, q.ItemIds);
        return ReportPaging.Page(rows.Sort(StockReportSorts.LowStock, q.Sort), q.Page, q.PageSize, q.Export);
    }
}

internal static class LowStock
{
    /// <summary>The items under their reorder level in at least one of the caller's warehouses, by the rule of
    /// <see cref="RowsAsync"/> (no balance row = 0). An item under it in two warehouses is there twice: ask with
    /// <c>Contains</c>.</summary>
    private static IQueryable<Guid> ItemIds(InventoryDbContext db, IWarehouseContext warehouses, Guid? warehouseId)
    {
        IQueryable<StockBalance> balances = db.StockBalances.ApplyWarehouseScope(warehouses);
        IQueryable<ItemReorderLevel> levels = db.ItemReorderLevels;
        if (!warehouses.HasAllWarehouses)
        {
            levels = levels.Where(r => warehouses.ScopedWarehouseIds.Contains(r.WarehouseId));
        }

        if (warehouseId is { } one)
        {
            levels = levels.Where(r => r.WarehouseId == one);
        }

        return levels
            .Where(r => (balances.Where(b => b.ItemId == r.ItemId && b.WarehouseId == r.WarehouseId).Sum(b => (decimal?)b.ActualQty) ?? 0) < r.MinQty)
            .Select(r => r.ItemId);
    }

    /// <summary>Of <paramref name="items"/>, those under their reorder level, themselves or by an active variant, in at least one of the
    /// caller's warehouses (or in <paramref name="warehouseId"/>). The items list and the dashboard both ask here, so the figure is
    /// the number of rows it opens.</summary>
    public static IQueryable<Item> Under(InventoryDbContext db, IWarehouseContext warehouses, IQueryable<Item> items, Guid? warehouseId = null)
    {
        IQueryable<Guid> low = ItemIds(db, warehouses, warehouseId);
        return items.Where(i => low.Contains(i.Id) || db.Items.Any(v => v.VariantOfId == i.Id && v.IsActive && low.Contains(v.Id)));
    }

    public static async Task<List<LowStockRow>> RowsAsync(
        InventoryDbContext db, IWarehouseContext warehouses, Guid? warehouseId, CancellationToken ct, IReadOnlyList<Guid>? wanted = null)
    {
        IQueryable<ItemReorderLevel> asked = db.ItemReorderLevels.AsNoTracking().Where(r => warehouseId == null || r.WarehouseId == warehouseId);
        if (wanted is { Count: > 0 })
        {
            Guid[] named = [.. wanted.Distinct()];
            asked = asked.Where(r => named.Contains(r.ItemId)
                || db.Items.Any(i => i.Id == r.ItemId && i.VariantOfId != null && named.Contains(i.VariantOfId.Value)));
        }

        var levels = await asked
            .Select(r => new { r.ItemId, r.WarehouseId, r.MinQty }).ToListAsync(ct);
        levels = [.. levels.Where(l => warehouses.HasAllWarehouses || warehouses.ScopedWarehouseIds.Contains(l.WarehouseId))];
        Guid[] itemIds = [.. levels.Select(l => l.ItemId).Distinct()];
        Dictionary<(Guid, Guid), decimal> held = (await db.StockBalances.AsNoTracking().ApplyWarehouseScope(warehouses)
                .Where(b => itemIds.Contains(b.ItemId)).Select(b => new { b.ItemId, b.WarehouseId, b.ActualQty }).ToListAsync(ct))
            .ToDictionary(b => (b.ItemId, b.WarehouseId), b => b.ActualQty);
        var below = levels.Select(l => new { l.ItemId, l.WarehouseId, l.MinQty, Qty = held.GetValueOrDefault((l.ItemId, l.WarehouseId)) }).Where(x => x.Qty < x.MinQty).ToList();
        Guid[] ids = [.. below.Select(b => b.ItemId).Distinct()];
        Guid[] whIds = [.. below.Select(b => b.WarehouseId).Distinct()];
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => new { i.Code, i.NameAr, i.VariantOfId }, ct);
        Dictionary<Guid, string> whs = await db.Warehouses.AsNoTracking().Where(w => whIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w.NameAr, ct);
        // association_docs#242: a draft is not on order yet, so it never lowers what «شراء» asks for.
        var ordered = await db.PurchaseOrders.AsNoTracking().ApplyWarehouseScope(warehouses)
            .Where(p => whIds.Contains(p.WarehouseId) && (p.Status == PurchaseOrderStatus.InProgress || p.Status == PurchaseOrderStatus.PartiallyReceived))
            .Join(db.PurchaseOrderLines.Where(l => ids.Contains(l.ProductId)), p => p.Id, l => l.PurchaseOrderId,
                (p, l) => new { p.WarehouseId, l.ProductId, l.Quantity, l.ReceivedQuantity, l.ConversionFactor })
            .ToListAsync(ct);
        Dictionary<(Guid, Guid), decimal> onOrder = ordered.GroupBy(l => (l.ProductId, l.WarehouseId))
            .ToDictionary(g => g.Key, g => g.Sum(l => PurchaseOrderLine.RemainingStockQty(l.Quantity, l.ReceivedQuantity, l.ConversionFactor)));
        return [.. below.Select(b => new LowStockRow(b.ItemId, items.GetValueOrDefault(b.ItemId)?.Code ?? "—", items.GetValueOrDefault(b.ItemId)?.NameAr ?? "—",
                b.WarehouseId, whs.GetValueOrDefault(b.WarehouseId, "—"), b.Qty, b.MinQty, b.MinQty - b.Qty, items.GetValueOrDefault(b.ItemId)?.VariantOfId,
                onOrder.GetValueOrDefault((b.ItemId, b.WarehouseId))))
            .OrderByDescending(r => r.Shortfall).ThenBy(r => r.ItemCode).ThenBy(r => r.WarehouseId)];
    }
}

internal sealed class GetIssuesByFamilyValidator : AbstractValidator<GetIssuesByFamilyQuery>
{
    public GetIssuesByFamilyValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        this.ApplyDateRangeRules(q => q.From, q => q.To);
        this.ApplySortRules(q => q.Sort, StockReportSorts.Issues.Keys);
    }
}

/// <summary>Issues to families net of their returns (a return is an SI with IsReturn, same family): value and quantity are
/// −Σ the vouchers' ledger rows, so a return subtracts what it brings back. Documents counts the issues only.</summary>
internal sealed class GetIssuesByFamilyHandler(InventoryDbContext db, IWarehouseContext warehouses, IFamilyDirectory families)
    : IQueryHandler<GetIssuesByFamilyQuery, IReadOnlyList<IssuesByFamilyRow>>
{
    public async Task<Result<IReadOnlyList<IssuesByFamilyRow>>> HandleAsync(GetIssuesByFamilyQuery q, CancellationToken ct = default)
    {
        IQueryable<StockDocument> docs = db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses)
            .Where(d => d.IsActive && d.DocType == DocType.StockIssue && d.Status == DocStatus.Submitted && d.FamilyId != null && d.IssueTo == IssueTo.Family
                || d.IsActive && d.DocType == DocType.StockIssue && d.Status == DocStatus.Submitted && d.FamilyId != null && d.IsReturn);
        if (q.FamilyId is { } family)
        {
            docs = docs.Where(d => d.FamilyId == family);
        }

        if (q.From is { } from)
        {
            docs = docs.Where(d => d.PostingDate >= from);
        }

        if (q.To is { } to)
        {
            docs = docs.Where(d => d.PostingDate <= to);
        }

        var sums = await docs.Select(d => new
        {
            FamilyId = d.FamilyId!.Value,
            d.IsReturn,
            Qty = db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.StockIssue && !e.IsReversal).Sum(e => (decimal?)e.ActualQty) ?? 0,
            Value = db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.StockIssue && !e.IsReversal).Sum(e => (decimal?)e.StockValueDifference) ?? 0,
        }).ToListAsync(ct);
        var names = (await families.GetAsync([.. sums.Select(s => s.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id);
        List<IssuesByFamilyRow> rows = [.. sums.GroupBy(s => s.FamilyId).Select(g => new IssuesByFamilyRow(
                g.Key, names.GetValueOrDefault(g.Key)?.Number, names.GetValueOrDefault(g.Key)?.FullNameAr, g.Count(x => !x.IsReturn), -g.Sum(x => x.Qty), -g.Sum(x => x.Value)))
            .OrderByDescending(r => r.Value).ThenBy(r => r.FamilyNumber).ThenBy(r => r.FamilyId)];
        return ReportPaging.Page(rows.Sort(StockReportSorts.Issues, q.Sort), q.Page, q.PageSize, q.Export);
    }
}

internal sealed class GetReceiptsBySupplierValidator : AbstractValidator<GetReceiptsBySupplierQuery>
{
    public GetReceiptsBySupplierValidator()
    {
        this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
        this.ApplyDateRangeRules(q => q.From, q => q.To);
        RuleFor(q => q.Kind).Must(k => k is null || EnumInput.TryParseDefined<ReceiptKind>(k, out _)).WithMessage("النوع: Purchase أو Donation.");
        this.ApplySortRules(q => q.Sort, StockReportSorts.Receipts.Keys);
    }
}

/// <summary>Receipts per supplier / donor and kind, net of their returns (a PR return takes its original's kind).</summary>
internal sealed class GetReceiptsBySupplierHandler(InventoryDbContext db, IWarehouseContext warehouses, ISupplierDirectory suppliers)
    : IQueryHandler<GetReceiptsBySupplierQuery, IReadOnlyList<ReceiptsBySupplierRow>>
{
    public async Task<Result<IReadOnlyList<ReceiptsBySupplierRow>>> HandleAsync(GetReceiptsBySupplierQuery q, CancellationToken ct = default)
    {
        IQueryable<StockDocument> docs = db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses)
            .Where(d => d.IsActive && d.DocType == DocType.PurchaseReceipt && d.Status == DocStatus.Submitted && d.SupplierId != null);
        if (q.SupplierId is { } supplier)
        {
            docs = docs.Where(d => d.SupplierId == supplier);
        }

        if (q.From is { } from)
        {
            docs = docs.Where(d => d.PostingDate >= from);
        }

        if (q.To is { } to)
        {
            docs = docs.Where(d => d.PostingDate <= to);
        }

        var sums = await docs.Select(d => new
        {
            SupplierId = d.SupplierId!.Value,
            d.IsReturn,
            Kind = d.IsReturn ? db.StockDocuments.Where(o => o.Id == d.ReturnAgainstId).Select(o => o.ReceiptKind).FirstOrDefault() : d.ReceiptKind,
            Qty = db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.PurchaseReceipt && !e.IsReversal).Sum(e => (decimal?)e.ActualQty) ?? 0,
            Value = db.StockLedgerEntries.Where(e => e.VoucherId == d.Id && e.VoucherType == VoucherType.PurchaseReceipt && !e.IsReversal).Sum(e => (decimal?)e.StockValueDifference) ?? 0,
        }).ToListAsync(ct);
        if (q.Kind is not null && EnumInput.TryParseDefined(q.Kind, out ReceiptKind kind))
        {
            sums = [.. sums.Where(s => s.Kind == kind)];
        }

        var names = (await suppliers.GetAsync([.. sums.Select(s => s.SupplierId).Distinct()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        List<ReceiptsBySupplierRow> rows = [.. sums.GroupBy(s => (s.SupplierId, Kind: s.Kind ?? ReceiptKind.Purchase)).Select(g => new ReceiptsBySupplierRow(
                g.Key.SupplierId, names.GetValueOrDefault(g.Key.SupplierId), g.Key.Kind.ToString(), g.Key.Kind == ReceiptKind.Donation ? "تبرع" : "شراء",
                g.Count(x => !x.IsReturn), g.Sum(x => x.Qty), g.Sum(x => x.Value)))
            .OrderByDescending(r => r.Value).ThenBy(r => r.SupplierNameAr).ThenBy(r => r.SupplierId).ThenBy(r => r.Kind, StringComparer.Ordinal)];
        return ReportPaging.Page(rows.Sort(StockReportSorts.Receipts, q.Sort), q.Page, q.PageSize, q.Export);
    }
}

/// <summary>The inventory dashboard (Dashboard.View), in the caller's warehouses (optionally one). association_docs#248: each of its
/// five figures counts by the rule of the list it opens.</summary>
internal sealed class GetInventoryDashboardHandler(InventoryDbContext db, IWarehouseContext warehouses, TimeProvider time, ICurrentUser user)
    : IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard>
{
    public async Task<Result<InventoryDashboard>> HandleAsync(GetInventoryDashboardQuery q, CancellationToken ct = default)
    {
        IQueryable<StockBalance> balances = db.StockBalances.AsNoTracking().ApplyWarehouseScope(warehouses);
        IQueryable<StockDocument> docs = db.StockDocuments.AsNoTracking().ApplyWarehouseScope(warehouses).Where(d => d.IsActive);
        if (q.WarehouseId is { } w)
        {
            balances = balances.Where(b => b.WarehouseId == w);
            docs = docs.Where(d => d.SourceWarehouseId == w || d.TargetWarehouseId == w);
        }

        var values = await balances.Join(db.Warehouses, b => b.WarehouseId, wh => wh.Id, (b, wh) => new { Kitchen = wh.IsKitchenStore, b.StockValue })
            .GroupBy(x => x.Kitchen).Select(g => new { g.Key, Value = g.Sum(x => x.StockValue) }).ToListAsync(ct);
        IQueryable<Item> items = db.Items.AsNoTracking().Where(i => i.IsActive && i.VariantOfId == null);
        int itemCount = await items.CountAsync(ct);
        int below = await LowStock.Under(db, warehouses, items, q.WarehouseId).CountAsync(ct);
        int devices = await UnitFilters.Apply(db, db.LendableUnits.AsNoTracking().ApplyWarehouseScope(db, warehouses), productId: null,
            nameof(LendableUnitStatus.OnLoan), condition: null, q.WarehouseId, supplierId: null, search: null).CountAsync(ct);
        var drafts = await docs.Where(d => d.Status == DocStatus.Draft).GroupBy(d => d.DocType).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int inTransit = await docs.CountAsync(d => d.Status == DocStatus.InTransit, ct);
        DateOnly today = OrganizationCalendar.Today(time);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        // The returns are in both lists, so they are in both figures.
        IQueryable<StockDocument> finished = docs.Where(d => d.Status == DocStatus.Submitted && d.PostingDate >= monthStart && d.PostingDate <= today);
        int receipts = await finished.CountAsync(d => d.DocType == DocType.PurchaseReceipt, ct);
        int issues = await finished.CountAsync(d => d.DocType == DocType.StockIssue, ct);
        List<decimal> donations = await docs.Where(d => d.DocType == DocType.PurchaseReceipt && !d.IsReturn && d.ReceiptKind == ReceiptKind.Donation
                && d.Status == DocStatus.Submitted && d.PostingDate >= monthStart && d.PostingDate <= today)
            .Select(d => db.StockDocumentItems.Where(l => l.DocumentId == d.Id).Sum(l => (decimal?)l.Amount) ?? 0).ToListAsync(ct);
        bool prices = Documents.StockPrices.Shown(user);
        return new InventoryDashboard(
            prices ? values.FirstOrDefault(v => !v.Key)?.Value ?? 0 : null, prices ? values.FirstOrDefault(v => v.Key)?.Value ?? 0 : null, below,
            Enum.GetValues<DocType>().ToDictionary(t => t.ToString(), t => drafts.FirstOrDefault(d => d.Key == t)?.N ?? 0),
            inTransit, donations.Count, prices ? donations.Sum() : null, itemCount, devices, receipts, issues);
    }
}
