using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Errors;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Lendings;

/// <summary>
/// INV3 (plan §2b, P4 step 7): the lending item page - <c>GET /api/inventory/items/{id}/lending/overview</c> (Lending.View).
/// 404 for an item that is not a lending item. Unit, value and retirement figures are narrowed by the caller's warehouse scope
/// (a unit by its warehouse, or its open loan's / latest retirement's warehouse - the shared unit scope); the overdue / due
/// soon / open-ended counts come from the lending dashboard's own query with this item, so the two never disagree.
/// </summary>
internal sealed class GetLendingItemOverviewHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, Beneficiaries.Contracts.IFamilyDirectory families,
    ISupplierDirectory suppliers, ICurrentUser user)
    : IQueryHandler<GetLendingItemOverviewQuery, LendingItemOverview>
{
    public async Task<Result<LendingItemOverview>> HandleAsync(GetLendingItemOverviewQuery q, CancellationToken ct = default)
    {
        var item = await db.Items.AsNoTracking().Where(i => i.Id == q.ItemId && i.IsLendable)
            .Select(i => new { i.Id, i.Code, i.NameAr, i.ItemGroupId, i.DefaultLoanDays }).FirstOrDefaultAsync(ct);
        if (item is null)
        {
            return Result.Failure<LendingItemOverview>(ProductErrors.NotFound);
        }

        string? groupName = await db.ItemGroups.Where(g => g.Id == item.ItemGroupId).Select(g => g.NameAr).FirstOrDefaultAsync(ct);
        List<string> variant = await db.ItemVariantAttributes.Where(v => v.ItemId == item.Id)
            .Join(db.ItemAttributeValues, v => v.ValueId, a => a.Id, (v, a) => new { a.Value, a.SortOrder })
            .OrderBy(x => x.SortOrder).Select(x => x.Value).ToListAsync(ct);
        decimal value = await db.StockBalances.ApplyWarehouseScope(warehouseContext).Where(b => b.ItemId == item.Id).SumAsync(b => (decimal?)b.StockValue, ct) ?? 0;

        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.ProductId == item.Id && u.Status != LendableUnitStatus.Voided);
        var byStatus = await units.GroupBy(u => new { u.Status, Lost = u.WarehouseId == null })
            .Select(g => new { g.Key.Status, g.Key.Lost, N = g.Count(), Lent = g.Sum(u => u.TimesLent) }).ToListAsync(ct);
        int Count(LendableUnitStatus s) => byStatus.Where(x => x.Status == s).Sum(x => x.N);
        int lost = byStatus.Where(x => x.Status == LendableUnitStatus.PendingRetirement && x.Lost).Sum(x => x.N);

        LendingDashboard dash = (await new GetLendingDashboardHandler(db, warehouseContext, timeProvider, families)
            .HandleAsync(new GetLendingDashboardQuery(null, item.Id), ct)).Value!;
        List<double> days = await db.LendingItems
            .Where(i => i.HandedOverAtUtc != null && i.ReturnedOn != null && units.Any(u => u.Id == i.UnitId))
            .Join(db.Lendings, i => i.LendingId, l => l.Id, (i, l) => (double)(i.ReturnedOn!.Value.DayNumber - l.LentOn.DayNumber))
            .ToListAsync(ct);

        var kpis = new LendingItemKpis(
            byStatus.Sum(x => x.N), Count(LendableUnitStatus.Available), Count(LendableUnitStatus.OnLoan), dash.Overdue, dash.DueSoon, dash.OpenEnded,
            Count(LendableUnitStatus.UnderMaintenance), Count(LendableUnitStatus.PendingRetirement), Count(LendableUnitStatus.Retired), lost,
            byStatus.Sum(x => x.Lent), days.Count == 0 ? null : Math.Round((decimal)days.Average(), 1));

        var retirements = await db.RetirementRequests.ApplyWarehouseScope(warehouseContext)
            .Select(r => new
            {
                r.Id,
                r.Number,
                r.Status,
                r.Reason,
                r.RequestedAtUtc,
                r.DecidedAtUtc,
                Units = db.RetirementRequestItems.Count(i => i.RequestId == r.Id
                    && (i.ProductId == item.Id || db.LendableUnits.Any(u => u.Id == i.UnitId && u.ProductId == item.Id))),
            })
            .Where(r => r.Units > 0).OrderByDescending(r => r.RequestedAtUtc).ThenBy(r => r.Id).Take(50).ToListAsync(ct);

        var donorRows = await units.GroupBy(u => new { u.SupplierId, u.Status }).Select(g => new { g.Key.SupplierId, g.Key.Status, N = g.Count() }).ToListAsync(ct);
        Guid[] supplierIds = [.. donorRows.Where(d => d.SupplierId != null).Select(d => d.SupplierId!.Value).Distinct()];
        var names = (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id, s => s.NameAr);
        List<LendingItemDonor> donors = [.. donorRows.GroupBy(d => d.SupplierId)
            .Select(g => new LendingItemDonor(g.Key, g.Key is { } sid ? names.GetValueOrDefault(sid) : null, g.Sum(x => x.N),
                g.ToDictionary(x => x.Status.ToString(), x => x.N)))
            .OrderByDescending(d => d.Units).ThenBy(d => d.SupplierNameAr)];

        return new LendingItemOverview(
            new LendingItemHeader(item.Id, item.Code, item.NameAr, item.ItemGroupId, groupName, variant, item.DefaultLoanDays,
                Documents.StockPrices.Shown(user) ? value : null),
            kpis,
            [.. retirements.Select(r => new LendingItemRetirement(
                r.Id, r.Number, r.Status.ToString(), LendingLabels.Ar(r.Status), r.Reason.ToString(), LendingLabels.Ar(r.Reason), r.Units, r.RequestedAtUtc, r.DecidedAtUtc))],
            donors);
    }
}

internal sealed class GetLendingItemEventsValidator : AbstractValidator<GetLendingItemEventsQuery>
{
    public GetLendingItemEventsValidator() => LendingPaging.Rules(this, q => q.Page, q => q.PageSize);
}

/// <summary>The item's timeline: every event of every (in-scope, not Voided) unit of the item, newest first, paged.</summary>
internal sealed class GetLendingItemEventsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendingItemEventsQuery, IReadOnlyList<LendingItemEvent>>
{
    public async Task<Result<IReadOnlyList<LendingItemEvent>>> HandleAsync(GetLendingItemEventsQuery q, CancellationToken ct = default)
    {
        if (!await db.Items.AnyAsync(i => i.Id == q.ItemId && i.IsLendable, ct))
        {
            return Result.Failure<IReadOnlyList<LendingItemEvent>>(ProductErrors.NotFound);
        }

        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.ProductId == q.ItemId && u.Status != LendableUnitStatus.Voided);
        var events = db.LendableUnitEvents.Join(units, e => e.UnitId, u => u.Id, (e, u) => new { Event = e, u.UnitNumber })
            .OrderByDescending(x => x.Event.OccurredAtUtc).ThenByDescending(x => x.Event.Id);
        int total = await events.CountAsync(ct);
        int size = Math.Clamp(q.PageSize ?? 20, 1, LendingPaging.MaxPageSize);
        var page = await events.Skip((q.Page ?? 0) * size).Take(size).ToListAsync(ct);
        return Result.Success<IReadOnlyList<LendingItemEvent>>(new PagedList<LendingItemEvent>(
            [.. page.Select(x => new LendingItemEvent(x.Event.UnitId, x.UnitNumber, UnitEventMapping.ToItem(x.Event)))], total));
    }
}

/// <summary>
/// D18 (plan P4 step 10): <c>GET /api/inventory/lending/reconcile</c> (Stock.View; KL-A6: every holder sees every warehouse) - every (lending item,
/// warehouse) whose balance differs from its in-warehouse units. Empty when the invariant holds. Org-wide by its permission:
/// the check must see every warehouse, so it reads through the caller's all-warehouse scope (a caller without it is refused
/// at the route).
/// </summary>
internal sealed class GetLendingReconcileHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendingReconcileQuery, IReadOnlyList<LendingReconcileRow>>
{
    public async Task<Result<IReadOnlyList<LendingReconcileRow>>> HandleAsync(GetLendingReconcileQuery q, CancellationToken ct = default)
    {
        IQueryable<Guid> lendable = db.Items.Where(i => i.IsLendable).Select(i => i.Id);
        var balances = await db.StockBalances.ApplyWarehouseScope(warehouseContext).Where(b => lendable.Contains(b.ItemId))
            .Select(b => new { b.ItemId, b.WarehouseId, b.ActualQty }).ToListAsync(ct);
        var counted = await db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.WarehouseId != null && (u.Status == LendableUnitStatus.Available || u.Status == LendableUnitStatus.UnderMaintenance
                || u.Status == LendableUnitStatus.PendingRetirement))
            .GroupBy(u => new { u.ProductId, WarehouseId = u.WarehouseId!.Value }).Select(g => new { g.Key.ProductId, g.Key.WarehouseId, N = g.Count() })
            .ToListAsync(ct);
        IReadOnlyList<LendingStockGap> gaps = LendingStockCheck.Gaps(
            balances.Select(b => (b.ItemId, b.WarehouseId, b.ActualQty)), counted.Select(c => (c.ProductId, c.WarehouseId, c.N)));
        Guid[] ids = [.. gaps.Select(g => g.ItemId).Distinct()];
        Dictionary<Guid, string> codes = await db.Items.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Code, ct);
        return Result.Success<IReadOnlyList<LendingReconcileRow>>(
            [.. gaps.Select(g => new LendingReconcileRow(g.ItemId, codes.GetValueOrDefault(g.ItemId, "—"), g.WarehouseId, g.Balance, g.Units))]);
    }
}
