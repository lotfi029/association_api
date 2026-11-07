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

    /// <summary>Days with the household: actual end (or today) − lent on; null while Draft / Cancelled.</summary>
    public static int? DaysOut(LendingStatus status, DateOnly lentOn, DateOnly? actualEnd, DateOnly today) =>
        status is LendingStatus.Draft or LendingStatus.Cancelled ? null : (actualEnd ?? today).DayNumber - lentOn.DayNumber;
}

/// <summary>Builds the unit rows of the lists, the unit page and the lending lines - one projection, set-based.</summary>
internal static class UnitReads
{
    private sealed record Row(
        Guid Id, string UnitNumber, Guid ProductId, string ProductNameAr, Guid BatchId, Guid? SupplierId, Guid? WarehouseId,
        string? SerialNumber, LendableUnitStatus Status, UnitCondition Condition, DateOnly AcquiredOn, int TimesLent, decimal? UnitValue);

    /// <summary>The rows of <paramref name="units"/> (already scoped, filtered and ordered) plus each one's holder - the open
    /// lending it is out on, read through the caller's warehouse scope.</summary>
    public static async Task<List<LendableUnitSummary>> ToSummariesAsync(
        InventoryDbContext db, IQueryable<LendableUnit> units, IWarehouseContext warehouseContext, CancellationToken ct)
    {
        List<Row> rows = await units
            .Join(db.Products, u => u.ProductId, p => p.Id, (u, p) => new Row(
                u.Id, u.UnitNumber, u.ProductId, p.NameAr, u.BatchId, u.SupplierId, u.WarehouseId, u.SerialNumber, u.Status, u.Condition,
                u.AcquiredOn, u.TimesLent, u.UnitValue))
            .ToListAsync(ct);
        Dictionary<Guid, UnitHolder> holders = await HoldersAsync(db, [.. rows.Where(r => r.Status == LendableUnitStatus.OnLoan || r.WarehouseId is null).Select(r => r.Id)], warehouseContext, ct);
        return [.. rows.Select(r => new LendableUnitSummary(
            r.Id, r.UnitNumber, r.ProductId, r.ProductNameAr, r.BatchId, r.SupplierId, r.WarehouseId, r.SerialNumber, r.Status.ToString(),
            LendingLabels.Ar(r.Status), r.Condition.ToString(), LendingLabels.Ar(r.Condition), r.AcquiredOn, r.TimesLent, r.UnitValue,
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
/// D7 / D-L10: the gap between a product's stock rows and its registered units, per (warehouse, batch). Org-wide by design:
/// turning the product flag on is master-data administration (Products.Update), and the rule needs every warehouse.
/// <para><b>AMS0002-exempt (non-handler list):</b> org-wide read of one product's units and stock - counts only.</para>
/// </summary>
internal static class LendableStockGap
{
    public sealed record Gap(Guid WarehouseId, Guid BatchId, Guid? SupplierId, decimal? UnitValue, decimal Stock, int Units);

#pragma warning disable AMS0002 // org-wide master-data check for one product (Products.Update); counts only - see class doc
    public static async Task<List<Gap>> ForProductAsync(InventoryDbContext db, Guid productId, CancellationToken ct)
    {
        var stock = await db.Stock.Where(s => s.ProductId == productId)
            .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new { s.WarehouseId, s.BatchId, b.SupplierId, b.UnitValue, s.Quantity })
            .ToListAsync(ct);
        var units = await UnitReads.CountedInStock(db.LendableUnits.Where(u => u.ProductId == productId))
            .GroupBy(u => new { WarehouseId = u.WarehouseId!.Value, u.BatchId })
            .Select(g => new { g.Key.WarehouseId, g.Key.BatchId, Count = g.Count() })
            .ToListAsync(ct);

        IEnumerable<(Guid WarehouseId, Guid BatchId)> keys = stock.Select(s => (s.WarehouseId, s.BatchId)).Union(units.Select(u => (u.WarehouseId, u.BatchId))).Distinct();
        return [.. keys.Select(k =>
        {
            var s = stock.FirstOrDefault(x => x.WarehouseId == k.WarehouseId && x.BatchId == k.BatchId);
            int count = units.FirstOrDefault(x => x.WarehouseId == k.WarehouseId && x.BatchId == k.BatchId)?.Count ?? 0;
            return new Gap(k.WarehouseId, k.BatchId, s?.SupplierId, s?.UnitValue, s?.Quantity ?? 0, count);
        })];
    }
#pragma warning restore AMS0002

    /// <summary>Units of the product that are not Retired / Voided - the flag can't be turned off while any exist.</summary>
#pragma warning disable AMS0002 // org-wide master-data check for one product (Products.Update); counts only - see class doc
    public static Task<bool> HasLiveUnitsAsync(InventoryDbContext db, Guid productId, CancellationToken ct) =>
        db.LendableUnits.AnyAsync(u => u.ProductId == productId && u.Status != LendableUnitStatus.Retired && u.Status != LendableUnitStatus.Voided, ct);
#pragma warning restore AMS0002

    /// <summary>
    /// LR-FIX-1 (D7): the numbers of the open documents that still carry a line for the product - Draft receipts,
    /// distributions, supplier returns, adjustments, kitchen issues, and Draft or Dispatched transfers. While any exists the
    /// lendable flag can't be turned on: confirming one afterwards would move stock without moving a unit.
    /// </summary>
#pragma warning disable AMS0002 // org-wide master-data check for one product (Products.Update); counts only - see class doc
    public static async Task<List<string>> OpenDocumentsAsync(InventoryDbContext db, Guid productId, CancellationToken ct)
    {
        List<string> numbers = [];
        numbers.AddRange(await db.StockReceipts.Where(r => r.Status == ReceiptStatus.Draft
            && db.StockReceiptItems.Any(i => i.ReceiptId == r.Id && i.ProductId == productId)).Select(r => r.ReceiptNumber).ToListAsync(ct));
        numbers.AddRange(await db.Distributions.Where(d => d.Status == DistributionStatus.Draft
            && db.DistributionItems.Any(i => i.DistributionId == d.Id && i.ProductId == productId)).Select(d => d.DistributionNumber).ToListAsync(ct));
        numbers.AddRange(await db.StockReturns.Where(r => r.Status == ReturnStatus.Draft
            && db.StockReturnItems.Any(i => i.ReturnId == r.Id && i.ProductId == productId)).Select(r => r.ReturnNumber).ToListAsync(ct));
        numbers.AddRange(await db.StockAdjustments.Where(a => a.Status == AdjustmentStatus.Draft
            && db.StockAdjustmentItems.Any(i => i.AdjustmentId == a.Id && i.ProductId == productId)).Select(a => a.AdjustmentNumber).ToListAsync(ct));
        numbers.AddRange(await db.KitchenIssues.Where(k => k.Status == KitchenIssueStatus.Draft
            && db.KitchenIssueItems.Any(i => i.IssueId == k.Id && i.ProductId == productId)).Select(k => k.Number).ToListAsync(ct));
        // LR-FIX-2: a Pending kitchen return puts the product back into a warehouse on receipt.
        numbers.AddRange(await db.KitchenReturnReceipts.Where(k => k.Status == KitchenReturnReceiptStatus.Pending
            && db.KitchenReturnReceiptItems.Any(i => i.ReceiptId == k.Id && i.ProductId == productId)).Select(k => k.Number).ToListAsync(ct));
        // LR-FIX-3: a Pending retirement request with a quantity line takes stock out on approval.
        numbers.AddRange(await db.RetirementRequests.Where(r => r.Status == RetirementStatus.Pending
            && db.RetirementRequestItems.Any(i => i.RequestId == r.Id && i.UnitId == null && i.ProductId == productId)).Select(r => r.Number).ToListAsync(ct));
        numbers.AddRange(await db.StockTransfers.Where(t => (t.Status == TransferStatus.Draft || t.Status == TransferStatus.Dispatched)
            && db.StockTransferItems.Any(i => i.TransferId == t.Id && i.ProductId == productId)).Select(t => t.TransferNumber).ToListAsync(ct));
        // INV2-S2a (LR-FIX-1 rule): a Draft stock entry, or an InTransit transfer, still moves stock on submit/receive.
        numbers.AddRange(await db.StockEntries.Where(e => e.IsActive && (e.Status == StockEntryStatus.Draft || e.Status == StockEntryStatus.InTransit)
            && db.StockEntryItems.Any(i => i.EntryId == e.Id && i.ProductId == productId)).Select(e => e.Number).ToListAsync(ct));
        // Review S3 C-5: a Draft count moves stock on submit.
        numbers.AddRange(await db.StockCounts.Where(c => c.IsActive && c.Status == StockCountStatus.Draft
            && db.StockCountItems.Any(i => i.CountId == c.Id && i.ProductId == productId && i.CountedQuantity != null)).Select(c => c.Number).ToListAsync(ct));
        return numbers;
    }
#pragma warning restore AMS0002

    /// <summary>
    /// LR-FIX-1 (D7, D12): true when any of the products is lendable - the confirm-time re-check of the add-time guard, for a
    /// line added before the flag was turned on. Master data only (no watched set).
    /// </summary>
    public static async Task<bool> AnyLendableAsync(InventoryDbContext db, IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        // FOR SHARE on every product row (ordered): the toggle takes FOR UPDATE and then counts open documents, so a confirm
        // and a toggle can't both see "not lendable" / "no open document".
        Guid[] ids = [.. productIds.Distinct().Order()];
        List<bool> flags = await db.Database.SqlQuery<bool>(
            $"SELECT \"IsLendable\" AS \"Value\" FROM inv.\"Products\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR SHARE").ToListAsync(ct);
        return flags.Contains(true);
    }

    /// <summary>LR-FIX-1: the product row lock the toggle, the registration and a receipt confirm take, so they never interleave.</summary>
    public static Task<List<Guid>> LockProductAsync(InventoryDbContext db, Guid productId, bool exclusive, CancellationToken ct) =>
        exclusive
            ? db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Products\" WHERE \"Id\" = {productId} FOR UPDATE").ToListAsync(ct)
            : db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM inv.\"Products\" WHERE \"Id\" = {productId} FOR SHARE").ToListAsync(ct);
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
}
