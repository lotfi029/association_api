using Beneficiaries.Contracts;
using BuildingBlocks;
using BuildingBlocks.Messaging;
using Inventory.Contracts;
using Inventory.Contracts.Reports;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Reports;

/// <summary>FR-DSH-001. Every count/value scope-narrowed to the caller's own kept warehouses,
/// matching every list endpoint elsewhere in the module - EXCEPT <see cref="InventoryDashboard.NeedsDueThisPeriod"/>,
/// which is org-wide by decision (INV-FIX-7/R15 corrects this doc comment, which previously said
/// "every" without exception): a <c>BeneficiaryNeed</c> carries no <c>WarehouseId</c> of its own
/// (N1's own shape), so its confirmed-distribution history necessarily spans every warehouse that
/// ever served the beneficiary - the same reasoning <c>GetNeedsFulfilmentReportHandler</c>
/// (<c>BeneficiaryReports.cs</c>) and <c>GetBeneficiaryDistributionHistoryHandler</c>
/// (<c>Features/Distribution/GetDistributions.cs</c>) already document for themselves. First
/// endpoint of its kind in this codebase - no aggregate-dashboard precedent existed in Hr to
/// mirror.</summary>
internal sealed class GetInventoryDashboardHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider, IBeneficiaryNeedReader needReader)
    : IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard>
{
    public async Task<Result<InventoryDashboard>> HandleAsync(GetInventoryDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly monthStart = new(today.Year, today.Month, 1);

        // KS-A1 (S3): the dashboard counts the main inventory by default (kind=Kitchen/All widens it).
        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext).ApplyWarehouseFilter(null, db.Warehouses, query.Kind);
        IQueryable<Guid>? kindIds = WarehouseScopeExtensions.KindIds(null, query.Kind, db.Warehouses);
        decimal totalStockValue = await stock
            .Join(db.ProductBatches.AsNoTracking(), s => s.BatchId, b => b.Id, (s, b) => new { s.Quantity, b.UnitValue })
            .Where(x => x.UnitValue != null)
            .SumAsync(x => x.Quantity * x.UnitValue!.Value, ct);

        IQueryable<Domain.Products.ProductStockLevel> levels = db.ProductStockLevels.AsNoTracking()
            .Where(l => warehouseContext.HasAllWarehouses || warehouseContext.ScopedWarehouseIds.Contains(l.WarehouseId));
        if (kindIds is not null)
        {
            levels = levels.Where(l => kindIds.Contains(l.WarehouseId));
        }

        int productsBelowMinimum = await levels
            .Where(l => (stock.Where(s => s.ProductId == l.ProductId && s.WarehouseId == l.WarehouseId).Sum(s => (decimal?)s.Quantity) ?? 0) < l.MinimumQuantity)
            .CountAsync(ct);

        int warningDays = await InventorySettingsReader.GetIntAsync(db, Domain.SettingKeys.ExpiryWarningDays, 30, ct);
        DateOnly horizon = today.AddDays(warningDays);
        int batchesExpiringSoon = await stock
            .Where(s => s.Quantity > 0)
            .Join(db.ProductBatches.AsNoTracking().Where(b => b.ExpiryDate != null && b.ExpiryDate <= horizon), s => s.BatchId, b => b.Id, (s, b) => b.Id)
            .Distinct()
            .CountAsync(ct);

        int distributionsThisMonth = await db.Distributions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .CountAsync(d => d.Status == DistributionStatus.Confirmed && d.DistributionDate >= monthStart, ct);

        int beneficiariesServedThisMonth = await db.Distributions.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(d => d.Status == DistributionStatus.Confirmed && d.DistributionDate >= monthStart)
            .Select(d => d.BeneficiaryId)
            .Distinct()
            .CountAsync(ct);

        NeedPeriodAnchor anchor = await InventorySettingsReader.GetEnumAsync(db, Domain.SettingKeys.NeedPeriodAnchor, NeedPeriodAnchor.Calendar, ct);

        // split-sup-ben Phase 4: BeneficiaryNeed now lives in its own module/schema -
        // IBeneficiaryNeedReader.GetActiveAllAsync() already filters to Active, matching this
        // handler's own former `Where(n => n.Status == NeedStatus.Active)` exactly.
        IReadOnlyList<NeedSnapshot> activeNeeds = await needReader.GetActiveAllAsync(ct);

        // INV-FIX-5/M7: one grouped query for every active need's own confirmed-distribution
        // history, replacing the previous per-need query inside this loop (N+1 - a real query per
        // active need, not just in theory). Stays org-wide, matching N7's own needs-fulfilment
        // exemption (a Need carries no WarehouseId of its own).
        Guid[] activeNeedIds = [.. activeNeeds.Select(n => n.Id)];
        ILookup<Guid, Domain.Beneficiaries.ConfirmedDistributionRecord> historyByNeed = (await db.DistributionItems.AsNoTracking()
            .Where(i => i.NeedId != null && activeNeedIds.Contains(i.NeedId.Value))
            .Join(db.Distributions.AsNoTracking().Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id,
                (i, d) => new { NeedId = i.NeedId!.Value, d.DistributionDate, i.Quantity })
            .ToListAsync(ct))
            .ToLookup(x => x.NeedId, x => new Domain.Beneficiaries.ConfirmedDistributionRecord(x.DistributionDate, x.Quantity));

        int needsDueThisPeriod = 0;
        foreach (NeedSnapshot need in activeNeeds)
        {
            List<Domain.Beneficiaries.ConfirmedDistributionRecord> history = [.. historyByNeed[need.Id]];

            // NeedSnapshot carries Frequency/Status as strings - parsed back into Inventory's own
            // internal enum copies (see ConfirmDistributionHandler's own identical comment).
            if (!EnumInput.TryParseDefined(need.Frequency, out NeedFrequency frequency))
            {
                throw new InvalidOperationException($"NeedSnapshot.Frequency '{need.Frequency}' is not a valid NeedFrequency - contract drift.");
            }

            if (!EnumInput.TryParseDefined(need.Status, out NeedStatus status))
            {
                throw new InvalidOperationException($"NeedSnapshot.Status '{need.Status}' is not a valid NeedStatus - contract drift.");
            }

            Domain.Beneficiaries.NeedDueResult? due = Domain.Beneficiaries.NeedDueEvaluator.Evaluate(
                frequency, need.StartDate, need.EndDate, need.RequiredQuantity, status, anchor, today, history);

            if (due is not null && due.Remaining > 0)
            {
                needsDueThisPeriod++;
            }
        }

        return Result.Success(new InventoryDashboard(
            totalStockValue, productsBelowMinimum, batchesExpiringSoon, distributionsThisMonth, beneficiariesServedThisMonth, needsDueThisPeriod));
    }
}
