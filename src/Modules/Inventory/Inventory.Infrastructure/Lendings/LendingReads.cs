using BuildingBlocks;
using Inventory.Contracts;
using Inventory.Contracts.Lending;
using Inventory.Domain;
using Inventory.Domain.Enums;
using Inventory.Domain.Lending;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Infrastructure.Lendings;

/// <summary>The three due windows of D8, read once per request from the settings.</summary>
internal sealed record LendingDueSettings(int DueSoonDays, int OpenFollowUpDays);

/// <summary>
/// LR (D8, owner review R7): the ONE place the due predicates live. Every caller passes the organisation's today
/// (<c>OrganizationCalendar.Today</c>) - nothing here reads the clock, and no SQL uses <c>CURRENT_DATE</c>/<c>now()</c>.
/// Overdue is Fixed only; an Open loan is never overdue, it is listed for follow-up after <c>OpenFollowUpDays</c>.
/// </summary>
internal static class LendingDue
{
    public static async Task<LendingDueSettings> SettingsAsync(InventoryDbContext db, CancellationToken ct) =>
        new(await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingDueSoonDays, 7, ct),
            await InventorySettingsReader.GetIntAsync(db, SettingKeys.LendingOpenFollowUpDays, 180, ct));

    public static bool IsOut(LendingStatus status) => status is LendingStatus.Active or LendingStatus.PartiallyReturned;

    public static bool IsOverdue(LendingStatus status, LendingPeriodType type, DateOnly? expected, DateOnly today) =>
        IsOut(status) && type == LendingPeriodType.Fixed && expected is { } date && date < today;

    public static bool IsDueSoon(LendingStatus status, LendingPeriodType type, DateOnly? expected, DateOnly today, LendingDueSettings settings) =>
        IsOut(status) && type == LendingPeriodType.Fixed && expected is { } date && date >= today && date <= today.AddDays(settings.DueSoonDays);

    public static bool IsOpenFollowUp(LendingStatus status, LendingPeriodType type, DateOnly lentOn, DateOnly today, LendingDueSettings settings) =>
        IsOut(status) && type == LendingPeriodType.Open && lentOn <= today.AddDays(-settings.OpenFollowUpDays);

    /// <summary>The same three predicates as query filters (translated to SQL with <paramref name="today"/> as a parameter).</summary>
    public static IQueryable<Domain.Lending.Lending> WhereOverdue(IQueryable<Domain.Lending.Lending> q, DateOnly today) =>
        q.Where(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned)
            && l.PeriodType == LendingPeriodType.Fixed && l.ExpectedReturnDate < today);

    public static IQueryable<Domain.Lending.Lending> WhereDueSoon(IQueryable<Domain.Lending.Lending> q, DateOnly today, LendingDueSettings s)
    {
        DateOnly until = today.AddDays(s.DueSoonDays);
        return q.Where(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned)
            && l.PeriodType == LendingPeriodType.Fixed && l.ExpectedReturnDate >= today && l.ExpectedReturnDate <= until);
    }

    public static IQueryable<Domain.Lending.Lending> WhereOpenFollowUp(IQueryable<Domain.Lending.Lending> q, DateOnly today, LendingDueSettings s)
    {
        DateOnly before = today.AddDays(-s.OpenFollowUpDays);
        return q.Where(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned)
            && l.PeriodType == LendingPeriodType.Open && l.LentOn <= before);
    }

    /// <summary>#243 «المطلوب الآن»: the loans of the three filters above, in one query.</summary>
    public static IQueryable<Domain.Lending.Lending> WhereNow(IQueryable<Domain.Lending.Lending> q, DateOnly today, LendingDueSettings s)
    {
        DateOnly until = today.AddDays(s.DueSoonDays);
        DateOnly before = today.AddDays(-s.OpenFollowUpDays);
        return q.Where(l => (l.Status == LendingStatus.Active || l.Status == LendingStatus.PartiallyReturned)
            && (l.PeriodType == LendingPeriodType.Fixed && l.ExpectedReturnDate <= until
                || l.PeriodType == LendingPeriodType.Open && l.LentOn <= before));
    }

    /// <summary>The most urgent first: by the date to return on, so the most late lead and those due soon follow; then the open
    /// loans, the longest out first.</summary>
    public static IOrderedQueryable<Domain.Lending.Lending> MostUrgentFirst(IQueryable<Domain.Lending.Lending> q) =>
        q.OrderBy(l => l.PeriodType == LendingPeriodType.Open ? 1 : 0).ThenBy(l => l.ExpectedReturnDate).ThenBy(l => l.LentOn);

    /// <summary>Days with the household: actual end (or today) − lent on; null while Draft / Cancelled.</summary>
    public static int? DaysOut(LendingStatus status, DateOnly lentOn, DateOnly? actualEnd, DateOnly today) =>
        status is LendingStatus.Draft or LendingStatus.Cancelled ? null : (actualEnd ?? today).DayNumber - lentOn.DayNumber;
}

/// <summary>Builds the unit rows of the lists, the unit page and the lending lines - one projection, set-based.</summary>
internal static class UnitReads
{
    private sealed record Row(
        Guid Id, string UnitNumber, Guid ProductId, string ProductNameAr, Guid? SourceDocumentId, Guid? SupplierId, Guid? WarehouseId,
        string? SerialNumber, LendableUnitStatus Status, UnitCondition Condition, DateOnly AcquiredOn, int TimesLent, decimal? UnitValue);

    /// <summary>The rows of <paramref name="units"/> (already scoped, filtered and ordered) plus each one's holder - the open
    /// lending it is out on, read through the caller's warehouse scope. Its value only with
    /// <paramref name="prices"/> (association_docs#249).</summary>
    public static async Task<List<LendableUnitSummary>> ToSummariesAsync(
        InventoryDbContext db, IQueryable<LendableUnit> units, IWarehouseContext warehouseContext, bool prices, CancellationToken ct)
    {
        List<Row> rows = await units
            .Join(db.Items, u => u.ProductId, p => p.Id, (u, p) => new Row(
                u.Id, u.UnitNumber, u.ProductId, p.NameAr,
                db.StockDocumentItems.Where(l => l.Id == u.SourceDocumentItemId).Select(l => (Guid?)l.DocumentId).FirstOrDefault(), u.SupplierId, u.WarehouseId, u.SerialNumber, u.Status, u.Condition,
                u.AcquiredOn, u.TimesLent, u.UnitValue))
            .ToListAsync(ct);
        Dictionary<Guid, UnitHolder> holders = await HoldersAsync(db, [.. rows.Where(r => r.Status == LendableUnitStatus.OnLoan || r.WarehouseId is null).Select(r => r.Id)], warehouseContext, ct);
        return [.. rows.Select(r => new LendableUnitSummary(
            r.Id, r.UnitNumber, r.ProductId, r.ProductNameAr, r.SourceDocumentId, r.SupplierId, r.WarehouseId, r.SerialNumber, r.Status.ToString(),
            LendingLabels.Ar(r.Status), r.Condition.ToString(), LendingLabels.Ar(r.Condition), r.AcquiredOn, r.TimesLent, prices ? r.UnitValue : null,
            holders.GetValueOrDefault(r.Id)))];
    }

    public static async Task<Dictionary<Guid, UnitHolder>> HoldersAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> unitIds, IWarehouseContext warehouseContext, CancellationToken ct)
    {
        if (unitIds.Count == 0)
        {
            return [];
        }

        var open = await db.LendingItems
            .Where(i => unitIds.Contains(i.UnitId) && i.HandedOverAtUtc != null && i.ClosedAtUtc == null)
            .Join(db.Lendings.ApplyWarehouseScope(warehouseContext), i => i.LendingId, l => l.Id, (i, l) => new
            {
                i.UnitId,
                l.Id,
                l.Number,
                l.FamilyId,
                l.BeneficiaryId,
                l.LentOn,
                l.PeriodType,
                l.ExpectedReturnDate,
            })
            .ToListAsync(ct);
        return open.GroupBy(o => o.UnitId).ToDictionary(
            g => g.Key,
            g =>
            {
                var o = g.First();
                return new UnitHolder(o.Id, o.Number, o.FamilyId, o.BeneficiaryId, o.LentOn, o.PeriodType.ToString(), o.ExpectedReturnDate);
            });
    }

    /// <summary>D7: the units a stock row must equal - in a warehouse and Available, UnderMaintenance or PendingRetirement.</summary>
    public static IQueryable<LendableUnit> CountedInStock(IQueryable<LendableUnit> units) =>
        units.Where(u => u.WarehouseId != null
            && (u.Status == LendableUnitStatus.Available || u.Status == LendableUnitStatus.UnderMaintenance || u.Status == LendableUnitStatus.PendingRetirement));
}

/// <summary>
/// LR-FIX-1 (owner decision): a <i>lost line</i> is a unit line of a retirement request raised by a return whose line for that
/// unit was <see cref="ReturnLineOutcome.Lost"/>. A lost line is final - the request can only be approved; the device, if
/// found later, comes back through «عُثر عليه».
/// </summary>
internal static class LostUnits
{
    /// <summary>(request id, unit id) of every lost line of the given requests. Callers already scope-checked the requests.</summary>
#pragma warning disable AMS0002 // the caller already passed the request's warehouse scope (or org-wide approval) - the ids come from it
    public static async Task<HashSet<(Guid RequestId, Guid UnitId)>> ForRequestsAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> requestIds, CancellationToken ct)
    {
        var rows = await db.RetirementRequestItems
            .Where(i => requestIds.Contains(i.RequestId) && i.UnitId != null)
            .Join(db.RetirementRequests.Where(r => r.SourceReturnId != null), i => i.RequestId, r => r.Id, (i, r) => new { i.RequestId, i.UnitId, r.SourceReturnId })
            .Where(x => db.LendingReturnItems.Any(ri => ri.ReturnId == x.SourceReturnId && ri.Outcome == ReturnLineOutcome.Lost
                && db.LendingItems.Any(li => li.Id == ri.LendingItemId && li.UnitId == x.UnitId)))
            .Select(x => new { x.RequestId, UnitId = x.UnitId!.Value })
            .ToListAsync(ct);
        return [.. rows.Select(r => (r.RequestId, r.UnitId))];
    }
#pragma warning restore AMS0002

    /// <summary>The household and lending a Retired unit was lost from: its latest approved lost line, else null.</summary>
#pragma warning disable AMS0002 // one unit's own retirement and lending rows - the caller passed the warehouse write gate (found)
    public static async Task<(Guid RequestId, string RequestNumber, Guid WarehouseId, Guid FamilyId, Guid LendingId, string LendingNumber)?> LastLostAsync(
        InventoryDbContext db, Guid unitId, CancellationToken ct)
    {
        var row = await db.RetirementRequestItems.Where(i => i.UnitId == unitId)
            .Join(db.RetirementRequests.Where(r => r.Status == RetirementStatus.Approved && r.SourceReturnId != null),
                i => i.RequestId, r => r.Id, (i, r) => new { r.Id, r.Number, r.WarehouseId, r.SourceReturnId, r.DecidedAtUtc })
            .Join(db.LendingReturns, x => x.SourceReturnId, ret => ret.Id, (x, ret) => new { x.Id, x.Number, x.WarehouseId, x.SourceReturnId, x.DecidedAtUtc, ret.LendingId })
            .Join(db.Lendings, x => x.LendingId, l => l.Id, (x, l) => new { x.Id, x.Number, x.WarehouseId, x.SourceReturnId, x.DecidedAtUtc, l.FamilyId, LendingId = l.Id, LendingNumber = l.Number })
            .Where(x => db.LendingReturnItems.Any(ri => ri.ReturnId == x.SourceReturnId && ri.Outcome == ReturnLineOutcome.Lost
                && db.LendingItems.Any(li => li.Id == ri.LendingItemId && li.UnitId == unitId)))
            .OrderByDescending(x => x.DecidedAtUtc).FirstOrDefaultAsync(ct);
        return row is null ? null : (row.Id, row.Number, row.WarehouseId, row.FamilyId, row.LendingId, row.LendingNumber);
    }
#pragma warning restore AMS0002

    /// <summary>What «عُثر عليه» of a Retired unit undoes: its latest approved lost line, while that retirement is still the last
    /// thing that changed its state - a unit found once is not found again. Null for a unit retired for any other reason.</summary>
    public static async Task<(Guid RequestId, string RequestNumber, Guid WarehouseId, Guid FamilyId, Guid LendingId, string LendingNumber)?> FoundSourceAsync(
        InventoryDbContext db, Guid unitId, CancellationToken ct)
    {
        if (await LastLostAsync(db, unitId, ct) is not { } source)
        {
            return null;
        }

        LendableUnitEvent? last = await db.LendableUnitEvents.Where(e => e.UnitId == unitId && e.EventType != UnitEventType.PeriodChanged)
            .OrderByDescending(e => e.OccurredAtUtc).ThenByDescending(e => e.Id).FirstOrDefaultAsync(ct);
        return last?.EventType == UnitEventType.Retired && last.DocumentId == source.RequestId ? source : null;
    }
}
