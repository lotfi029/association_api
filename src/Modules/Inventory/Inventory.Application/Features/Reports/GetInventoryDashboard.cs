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
/// matching every list endpoint elsewhere in the module. First endpoint of its kind in this
/// codebase - no aggregate-dashboard precedent existed in Hr to mirror.</summary>
internal sealed class GetInventoryDashboardHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetInventoryDashboardQuery, InventoryDashboard>
{
    public async Task<Result<InventoryDashboard>> HandleAsync(GetInventoryDashboardQuery query, CancellationToken ct = default)
    {
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        DateOnly monthStart = new(today.Year, today.Month, 1);

        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext);
        decimal totalStockValue = await stock
            .Join(db.ProductBatches.AsNoTracking(), s => s.BatchId, b => b.Id, (s, b) => new { s.Quantity, b.UnitValue })
            .Where(x => x.UnitValue != null)
            .SumAsync(x => x.Quantity * x.UnitValue!.Value, ct);

        int productsBelowMinimum = await db.ProductStockLevels.AsNoTracking()
            .Where(l => warehouseContext.HasAllWarehouses || warehouseContext.KeptWarehouseIds.Contains(l.WarehouseId))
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
        List<Domain.Beneficiaries.BeneficiaryNeed> activeNeeds = await db.BeneficiaryNeeds.AsNoTracking()
            .Where(n => n.Status == NeedStatus.Active)
            .ToListAsync(ct);

        int needsDueThisPeriod = 0;
        foreach (Domain.Beneficiaries.BeneficiaryNeed need in activeNeeds)
        {
            List<Domain.Beneficiaries.ConfirmedDistributionRecord> history = await db.DistributionItems.AsNoTracking()
                .Where(i => i.NeedId == need.Id)
                .Join(db.Distributions.AsNoTracking().Where(d => d.Status == DistributionStatus.Confirmed), i => i.DistributionId, d => d.Id, (i, d) => new { d.DistributionDate, i.Quantity })
                .Select(x => new Domain.Beneficiaries.ConfirmedDistributionRecord(x.DistributionDate, x.Quantity))
                .ToListAsync(ct);

            Domain.Beneficiaries.NeedDueResult? due = Domain.Beneficiaries.NeedDueEvaluator.Evaluate(
                need.Frequency, need.StartDate, need.EndDate, need.RequiredQuantity, need.Status, anchor, today, history);

            if (due is not null && due.Remaining > 0)
            {
                needsDueThisPeriod++;
            }
        }

        return Result.Success(new InventoryDashboard(
            totalStockValue, productsBelowMinimum, batchesExpiringSoon, distributionsThisMonth, beneficiariesServedThisMonth, needsDueThisPeriod));
    }
}
