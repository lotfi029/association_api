using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using LendingEntity = Inventory.Domain.Lending.Lending;

namespace Inventory.Application.Features.Lendings;

/// <summary>RP1 «لوحة الإعارة» (plan §9): counts in the caller's warehouse scope (standard warehouse filter + product), and the
/// overdue / due-soon / open-for-long lists (50 each, oldest first) with the household and the receiver's phone (D10).</summary>
internal sealed class GetLendingDashboardHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, IFamilyDirectory families)
    : IQueryHandler<GetLendingDashboardQuery, LendingDashboard>
{
    public async Task<Result<LendingDashboard>> HandleAsync(GetLendingDashboardQuery q, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        LendingDueSettings due = await LendingDue.SettingsAsync(db, ct);
        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db.LendingItems, db.Lendings, warehouseContext).Where(u => u.Status != LendableUnitStatus.Voided);
        IQueryable<LendingEntity> lendings = db.Lendings.ApplyWarehouseScope(warehouseContext);
        if (q.WarehouseId is { } w)
        {
            lendings = lendings.Where(l => l.WarehouseId == w);
            units = units.Where(u => u.WarehouseId == w || u.WarehouseId == null && db.LendingItems.Any(i => i.UnitId == u.Id && i.ClosedAtUtc == null
                && db.Lendings.Any(l => l.Id == i.LendingId && l.WarehouseId == w)));
        }

        if (q.ProductId is { } p)
        {
            units = units.Where(u => u.ProductId == p);
            lendings = lendings.Where(l => db.LendingItems.Any(i => i.LendingId == l.Id && db.LendableUnits.Any(u => u.Id == i.UnitId && u.ProductId == p)));
        }

        var counts = await units.GroupBy(u => u.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int Count(LendableUnitStatus s) => counts.FirstOrDefault(c => c.Key == s)?.N ?? 0;
        IQueryable<Guid> openItems(IQueryable<LendingEntity> src) =>
            db.LendingItems.Where(i => i.HandedOverAtUtc != null && i.ClosedAtUtc == null && src.Any(l => l.Id == i.LendingId)).Select(i => i.Id);
        int openEnded = await openItems(lendings.Where(l => l.PeriodType == LendingPeriodType.Open)).CountAsync(ct);
        int overdue = await openItems(LendingDue.WhereOverdue(lendings, today)).CountAsync(ct);
        int dueSoon = await openItems(LendingDue.WhereDueSoon(lendings, today, due)).CountAsync(ct);
        int pending = await db.RetirementRequests.ApplyWarehouseScope(warehouseContext).CountAsync(r => r.Status == RetirementStatus.Pending
            && (q.WarehouseId == null || r.WarehouseId == q.WarehouseId), ct);

        List<LendingDashboardRow> overdueList = await RowsAsync(LendingDue.WhereOverdue(lendings, today).OrderBy(l => l.ExpectedReturnDate), today, ct);
        List<LendingDashboardRow> soonList = await RowsAsync(LendingDue.WhereDueSoon(lendings, today, due).OrderBy(l => l.ExpectedReturnDate), today, ct);
        List<LendingDashboardRow> followList = await RowsAsync(LendingDue.WhereOpenFollowUp(lendings, today, due).OrderBy(l => l.LentOn), today, ct);
        return Result.Success(new LendingDashboard(
            Count(LendableUnitStatus.Available), Count(LendableUnitStatus.OnLoan), openEnded, overdue, dueSoon, Count(LendableUnitStatus.UnderMaintenance),
            pending, overdueList, soonList, followList));
    }

    private async Task<List<LendingDashboardRow>> RowsAsync(IQueryable<LendingEntity> q, DateOnly today, CancellationToken ct)
    {
        var rows = await q.Take(50).Select(l => new
        {
            l.Id,
            l.Number,
            l.FamilyId,
            l.ReceiverName,
            l.ReceiverPhone,
            l.LentOn,
            l.ExpectedReturnDate,
            Open = db.LendingItems.Count(i => i.LendingId == l.Id && i.HandedOverAtUtc != null && i.ClosedAtUtc == null),
        }).ToListAsync(ct);
        var fams = (await families.GetAsync([.. rows.Select(r => r.FamilyId).Distinct()], ct)).ToDictionary(f => f.Id);
        return [.. rows.Select(r => new LendingDashboardRow(
            r.Id, r.Number, r.FamilyId, fams.GetValueOrDefault(r.FamilyId)?.Number, fams.GetValueOrDefault(r.FamilyId)?.FullNameAr, r.ReceiverName, r.ReceiverPhone,
            r.LentOn, r.ExpectedReturnDate, r.Open, today.DayNumber - r.LentOn.DayNumber))];
    }
}

/// <summary>RP7 «سجل إعارات الصنف»: every handed-over line of the product's units, in the caller's lending scope, newest first.</summary>
internal sealed class GetProductLendingHistoryHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetProductLendingHistoryQuery, IReadOnlyList<ProductLendingHistoryRow>>
{
    public async Task<Result<IReadOnlyList<ProductLendingHistoryRow>>> HandleAsync(GetProductLendingHistoryQuery q, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var rows = from i in db.LendingItems
                   join l in db.Lendings.ApplyWarehouseScope(warehouseContext) on i.LendingId equals l.Id
                   join u in db.LendableUnits on i.UnitId equals u.Id
                   where u.ProductId == q.ProductId && i.HandedOverAtUtc != null
                   select new
                   {
                       l.Id,
                       l.Number,
                       UnitId = u.Id,
                       u.UnitNumber,
                       l.FamilyId,
                       l.LentOn,
                       i.ReturnedOn,
                       i.ConditionOut,
                       i.Outcome,
                       ItemId = i.Id,
                       ConditionIn = db.LendingReturnItems.Where(r => r.LendingItemId == i.Id).Select(r => (UnitCondition?)r.ConditionIn).FirstOrDefault(),
                   };
        if (q.From is { } f)
        {
            rows = rows.Where(r => r.LentOn >= f);
        }

        if (q.To is { } t)
        {
            rows = rows.Where(r => r.LentOn <= t);
        }

        rows = rows.OrderByDescending(r => r.LentOn).ThenBy(r => r.UnitNumber).ThenBy(r => r.ItemId);
        int total = await rows.CountAsync(ct);
        int size = Math.Clamp(q.PageSize ?? 20, 1, LendingPaging.MaxPageSize);
        var page = await rows.Skip((q.Page ?? 0) * size).Take(size).ToListAsync(ct);
        return Result.Success<IReadOnlyList<ProductLendingHistoryRow>>(new PagedList<ProductLendingHistoryRow>([.. page.Select(r => new ProductLendingHistoryRow(
            r.Id, r.Number, r.UnitId, r.UnitNumber, r.FamilyId, r.LentOn, r.ReturnedOn, (r.ReturnedOn ?? today).DayNumber - r.LentOn.DayNumber,
            r.ConditionOut.ToString(), LendingLabels.Ar(r.ConditionOut), r.ConditionIn?.ToString(), r.ConditionIn is { } c ? LendingLabels.Ar(c) : null,
            r.Outcome?.ToString(), r.Outcome is { } o ? LendingLabels.Ar(o) : null))], total));
    }
}

/// <summary>Plan §8 «أجهزة معارة» on the sponsor page: units donated (by product), on loan, total loans, households served (a
/// count only), retired - through <c>ILendingDirectory.BySupplierAsync</c>.</summary>
internal sealed class GetSupplierLendableUnitsHandler(ILendingDirectory lendings) : IQueryHandler<GetSupplierLendableUnitsQuery, SupplierLendingUnits>
{
    public async Task<Result<SupplierLendingUnits>> HandleAsync(GetSupplierLendableUnitsQuery q, CancellationToken ct = default) =>
        Result.Success(await lendings.BySupplierAsync(q.SupplierId, ct));
}
