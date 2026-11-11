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
/// matching every list endpoint elsewhere in the module (BS-A1: the org-wide <c>NeedsDueThisPeriod</c> went
/// with the Needs feature). First
/// endpoint of its kind in this codebase - no aggregate-dashboard precedent existed in Hr to
/// mirror.</summary>
internal sealed class GetInventoryDashboardHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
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

        // UOM: the minimum is in the default unit. Built outside the lambda - EF can't translate a method call inside it.
        IQueryable<Domain.Stock.Stock> defaultUnitStock = stock.InDefaultUnit(db);
        int productsBelowMinimum = await levels
            .Where(l => (defaultUnitStock.Where(s => s.ProductId == l.ProductId && s.WarehouseId == l.WarehouseId).Sum(s => (decimal?)s.Quantity) ?? 0) < l.MinimumQuantity)
            .CountAsync(ct);

        int warningDays = await InventorySettingsReader.GetIntAsync(db, Domain.SettingKeys.ExpiryWarningDays, 30, ct);
        DateOnly horizon = today.AddDays(warningDays);
        int batchesExpiringSoon = await stock
            .Where(s => s.Quantity > 0)
            .Join(db.ProductBatches.AsNoTracking().Where(b => b.ExpiryDate != null && b.ExpiryDate <= horizon), s => s.BatchId, b => b.Id, (s, b) => b.Id)
            .Distinct()
            .CountAsync(ct);

        // INV2-S4: a distribution is a Submitted Issue/Family stock entry.
        IQueryable<Domain.StockEntries.StockEntry> distributions = db.StockEntries.ApplyWarehouseScope(warehouseContext).AsNoTracking()
            .Where(d => d.IsActive && d.Purpose == StockEntryPurpose.Family && d.Status == StockEntryStatus.Submitted && d.PostingDate >= monthStart);
        int distributionsThisMonth = await distributions.CountAsync(ct);

        int beneficiariesServedThisMonth = await distributions
            .Select(d => d.FamilyId)
            .Distinct()
            .CountAsync(ct);

        return Result.Success(new InventoryDashboard(
            totalStockValue, productsBelowMinimum, batchesExpiringSoon, distributionsThisMonth, beneficiariesServedThisMonth));
    }
}
