using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain.Lending;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;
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
        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext).Where(u => u.Status != LendableUnitStatus.Voided);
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

        // #243: the loans of the lists, counted whole (a list stops at 50).
        int overdueLoans = await LendingDue.WhereOverdue(lendings, today).CountAsync(ct);
        int dueSoonLoans = await LendingDue.WhereDueSoon(lendings, today, due).CountAsync(ct);
        int followUpLoans = await LendingDue.WhereOpenFollowUp(lendings, today, due).CountAsync(ct);

        List<LendingDashboardRow> overdueList = await RowsAsync(LendingDue.WhereOverdue(lendings, today).OrderBy(l => l.ExpectedReturnDate), today, ct);
        List<LendingDashboardRow> soonList = await RowsAsync(LendingDue.WhereDueSoon(lendings, today, due).OrderBy(l => l.ExpectedReturnDate), today, ct);
        List<LendingDashboardRow> followList = await RowsAsync(LendingDue.WhereOpenFollowUp(lendings, today, due).OrderBy(l => l.LentOn), today, ct);
        return Result.Success(new LendingDashboard(
            Count(LendableUnitStatus.Available), Count(LendableUnitStatus.OnLoan), openEnded, overdue, dueSoon, Count(LendableUnitStatus.UnderMaintenance),
            pending, overdueList, soonList, followList, overdueLoans, dueSoonLoans, followUpLoans));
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
            r.LentOn, r.ExpectedReturnDate, r.Open, today.DayNumber - r.LentOn.DayNumber,
            fams.GetValueOrDefault(r.FamilyId)?.Phone, fams.GetValueOrDefault(r.FamilyId)?.Phone ?? r.ReceiverPhone))]; // LR-FIX-1: household phone first
    }
}

internal sealed class GetProductLendingHistoryValidator : AbstractValidator<GetProductLendingHistoryQuery>
{
    public GetProductLendingHistoryValidator() => LendingPaging.Rules(this, q => q.Page, q => q.PageSize); // LR-FIX-1: page ≥ 0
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

/// <summary>RP4 «استخدام الأجهزة»: the units counted per product and status in the caller's warehouse scope (Voided left out);
/// the loans in the range are the lines handed over between <c>From</c> and <c>To</c> (lent-on date); their average length is
/// over the closed ones (returned on − lent on), computed in memory after one grouped read.</summary>
internal sealed class GetLendingUtilisationHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetLendingUtilisationQuery, IReadOnlyList<LendingUtilisationRow>>
{
    public async Task<Result<IReadOnlyList<LendingUtilisationRow>>> HandleAsync(GetLendingUtilisationQuery q, CancellationToken ct = default)
    {
        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.Status != LendableUnitStatus.Voided);
        if (q.ProductId is { } p)
        {
            units = units.Where(u => u.ProductId == p);
        }

        if (q.WarehouseId is { } w)
        {
            units = units.Where(u => u.WarehouseId == w || u.WarehouseId == null && db.LendingItems.Any(i => i.UnitId == u.Id && i.ClosedAtUtc == null
                && db.Lendings.Any(l => l.Id == i.LendingId && l.WarehouseId == w)));
        }

        var counts = await units.GroupBy(u => new { u.ProductId, u.Status })
            .Select(g => new { g.Key.ProductId, g.Key.Status, N = g.Count(), Lent = g.Sum(u => u.TimesLent) }).ToListAsync(ct);
        var loans = await (from i in db.LendingItems
                           join l in db.Lendings on i.LendingId equals l.Id
                           join u in units on i.UnitId equals u.Id
                           where i.HandedOverAtUtc != null && (q.From == null || l.LentOn >= q.From) && (q.To == null || l.LentOn <= q.To)
                           select new { u.ProductId, l.LentOn, i.ReturnedOn, i.ClosedAtUtc }).ToListAsync(ct);
        Guid[] productIds = [.. counts.Select(c => c.ProductId).Distinct()];
        Dictionary<Guid, string> names = await db.Items.Where(pr => productIds.Contains(pr.Id)).Select(pr => new { pr.Id, pr.NameAr }).ToDictionaryAsync(x => x.Id, x => x.NameAr, ct);
        List<LendingUtilisationRow> rows = [.. productIds.Select(id =>
        {
            int N(LendableUnitStatus s) => counts.Where(c => c.ProductId == id && c.Status == s).Sum(c => c.N);
            int total = counts.Where(c => c.ProductId == id).Sum(c => c.N);
            int onLoan = N(LendableUnitStatus.OnLoan);
            var mine = loans.Where(l => l.ProductId == id).ToList();
            var closed = mine.Where(l => l.ClosedAtUtc != null && l.ReturnedOn != null).Select(l => l.ReturnedOn!.Value.DayNumber - l.LentOn.DayNumber).ToList();
            return new LendingUtilisationRow(
                id, names.GetValueOrDefault(id) ?? "", total, N(LendableUnitStatus.Available), onLoan, N(LendableUnitStatus.UnderMaintenance),
                N(LendableUnitStatus.Retired), total == 0 ? 0 : Math.Round(100m * onLoan / total, 1), counts.Where(c => c.ProductId == id).Sum(c => c.Lent),
                mine.Count, closed.Count == 0 ? null : Math.Round((decimal)closed.Average(), 1));
        }).OrderBy(r => r.ProductNameAr).ThenBy(r => r.ProductId)];
        return Result.Success<IReadOnlyList<LendingUtilisationRow>>(rows);
    }
}

/// <summary>RP6 «الأجهزة حسب المتبرع»: the units grouped by donor in the caller's warehouse scope; households served = the
/// distinct households any of the donor's units was handed over to. Donor names through <c>ISupplierDirectory</c>.</summary>
internal sealed class GetLendingByDonorHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers)
    : IQueryHandler<GetLendingByDonorQuery, IReadOnlyList<LendingByDonorRow>>
{
    public async Task<Result<IReadOnlyList<LendingByDonorRow>>> HandleAsync(GetLendingByDonorQuery q, CancellationToken ct = default)
    {
        IQueryable<LendableUnit> units = db.LendableUnits.ApplyWarehouseScope(db, warehouseContext)
            .Where(u => u.Status != LendableUnitStatus.Voided);
        if (q.SupplierId is { } sid)
        {
            units = units.Where(u => u.SupplierId == sid);
        }

        if (q.WarehouseId is { } w)
        {
            units = units.Where(u => u.WarehouseId == w || u.WarehouseId == null && db.LendingItems.Any(i => i.UnitId == u.Id && i.ClosedAtUtc == null
                && db.Lendings.Any(l => l.Id == i.LendingId && l.WarehouseId == w)));
        }

        var counts = await units.GroupBy(u => new { u.SupplierId, u.Status })
            .Select(g => new { g.Key.SupplierId, g.Key.Status, N = g.Count(), Lent = g.Sum(u => u.TimesLent) }).ToListAsync(ct);
        var served = await (from i in db.LendingItems
                            join l in db.Lendings on i.LendingId equals l.Id
                            join u in units on i.UnitId equals u.Id
                            where i.HandedOverAtUtc != null
                            select new { u.SupplierId, l.FamilyId }).Distinct().ToListAsync(ct);
        Guid?[] donorIds = [.. counts.Select(c => c.SupplierId).Distinct()];
        var names = (await suppliers.GetAsync([.. donorIds.OfType<Guid>()], ct)).ToDictionary(s => s.Id, s => s.NameAr);
        List<LendingByDonorRow> rows = [.. donorIds.Select(id =>
        {
            int N(LendableUnitStatus s) => counts.Where(c => c.SupplierId == id && c.Status == s).Sum(c => c.N);
            return new LendingByDonorRow(
                id, id is { } g ? names.GetValueOrDefault(g) : null, counts.Where(c => c.SupplierId == id).Sum(c => c.N), N(LendableUnitStatus.Available),
                N(LendableUnitStatus.OnLoan), N(LendableUnitStatus.Retired), counts.Where(c => c.SupplierId == id).Sum(c => c.Lent),
                served.Count(x => x.SupplierId == id));
        }).OrderBy(r => r.SupplierNameAr == null).ThenBy(r => r.SupplierNameAr).ThenBy(r => r.SupplierId)];
        return Result.Success<IReadOnlyList<LendingByDonorRow>>(rows);
    }
}
