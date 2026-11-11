using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.StockEntries;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.StockEntries;

internal sealed class GetStockSourcesValidator : AbstractValidator<GetStockSourcesQuery>
{
    public GetStockSourcesValidator() => RuleFor(q => q.WarehouseId).NotEmpty();
}

/// <summary>INV2-S5 (ported from the distribution reads). DS-A (A5): the sources with stock above zero in one
/// warehouse, from <c>ProductBatch.SupplierId</c> - suppliers and donors first, by name (names from
/// <see cref="ISupplierDirectory"/>), then the association's own unattributed stock last. Scope-checked
/// on the warehouse first (the existing guard's own 404 for an out-of-scope warehouse).</summary>
internal sealed class GetStockSourcesHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, TimeProvider timeProvider)
    : IQueryHandler<GetStockSourcesQuery, IReadOnlyList<StockSourceItem>>
{
    public const string AssociationNameAr = "مخزون الجمعية (بدون مورد)";

    public async Task<Result<IReadOnlyList<StockSourceItem>>> HandleAsync(GetStockSourcesQuery query, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, query.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<StockSourceItem>>(scope.Error);
        }

        // KS-A1 (S4): a kitchen store is never a distribution source.
        if (await db.Warehouses.AnyAsync(w => w.Id == query.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<IReadOnlyList<StockSourceItem>>(Domain.Errors.StockEntryErrors.WarehouseIsKitchenStore);
        }

        // FIX-3 (C1): only batches not expired as of today - the add-line FEFO refuses expired ones.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var rows = await db.Stock.ApplyWarehouseScope(warehouseContext)
            .Where(s => s.WarehouseId == query.WarehouseId && s.Quantity > 0)
            .Join(db.ProductBatches.Where(b => b.ExpiryDate == null || b.ExpiryDate >= today), s => s.BatchId, b => b.Id,
                (s, b) => new { b.SupplierId, s.ProductId, s.Quantity })
            .ToListAsync(ct);

        var groups = rows
            .GroupBy(r => r.SupplierId)
            .Select(g => new { SupplierId = g.Key, Quantity = g.Sum(r => r.Quantity), Products = g.Select(r => r.ProductId).Distinct().Count() })
            .ToList();

        Guid[] supplierIds = [.. groups.Where(g => g.SupplierId is not null).Select(g => g.SupplierId!.Value)];
        Dictionary<Guid, SupplierRef> names = supplierIds.Length == 0
            ? []
            : (await suppliers.GetAsync(supplierIds, ct)).ToDictionary(s => s.Id);

        List<StockSourceItem> items =
        [
            .. groups
                .Where(g => g.SupplierId is not null)
                .Select(g =>
                {
                    SupplierRef? supplier = names.GetValueOrDefault(g.SupplierId!.Value);
                    return new StockSourceItem(
                        nameof(DistributionSource.Supplier), g.SupplierId, supplier?.NameAr ?? g.SupplierId.ToString()!,
                        supplier?.SupplierType, g.Quantity, g.Products);
                })
                .OrderBy(i => i.NameAr, StringComparer.Ordinal).ThenBy(i => i.SupplierId),
            .. groups
                .Where(g => g.SupplierId is null)
                .Select(g => new StockSourceItem(nameof(DistributionSource.Association), null, AssociationNameAr, null, g.Quantity, g.Products)),
        ];

        return Result.Success<IReadOnlyList<StockSourceItem>>(items);
    }
}

internal sealed class GetAvailableStockValidator : AbstractValidator<GetAvailableStockQuery>
{
    public GetAvailableStockValidator()
    {
        RuleFor(q => q.WarehouseId).NotEmpty();
        RuleFor(q => q.Source).Must(DistributionSourceRules.IsValid).WithMessage("مصدر الصرف غير صالح.");
        RuleFor(q => q.SupplierId).NotNull().When(q => DistributionSourceRules.IsSupplier(q.Source))
            .WithMessage("يجب اختيار المورد أو المتبرع عند الصرف من مورد.");
        RuleFor(q => q.SupplierId).Null().When(q => DistributionSourceRules.IsValid(q.Source) && !DistributionSourceRules.IsSupplier(q.Source))
            .WithMessage("لا يُحدَّد مورد إلا عند اختيار مصدر «مورد / متبرع».");
    }
}

/// <summary>INV2-S5 (ported). DS-A (A6): batch-level rows with stock above zero in the
/// warehouse, filtered by the source rule (<see cref="DistributionSourceFilter"/>), FEFO-ordered (expiry
/// first, no-expiry last, then the batch's age). The client sums them per product for the line picker
/// and uses the rows as the override-batch options.</summary>
internal sealed class GetAvailableStockHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetAvailableStockQuery, IReadOnlyList<AvailableStockRow>>
{
    public async Task<Result<IReadOnlyList<AvailableStockRow>>> HandleAsync(GetAvailableStockQuery query, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, query.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<AvailableStockRow>>(scope.Error);
        }

        // KS-A1 (S4): a kitchen store is never a distribution source.
        if (await db.Warehouses.AnyAsync(w => w.Id == query.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<IReadOnlyList<AvailableStockRow>>(Domain.Errors.StockEntryErrors.WarehouseIsKitchenStore);
        }

        DistributionSource source = DistributionSourceRules.Parse(query.Source);
        Guid? supplierId = source == DistributionSource.Supplier ? query.SupplierId : null;

        IQueryable<Domain.Stock.Stock> stock = db.Stock.ApplyWarehouseScope(warehouseContext)
            .Where(s => s.WarehouseId == query.WarehouseId && s.Quantity > 0);
        if (query.ProductId is { } productId)
        {
            stock = stock.Where(s => s.ProductId == productId);
        }

        // FIX-3 (C1): not expired as of today - an expired batch is neither an add-line option nor an override one.
        DateOnly today = OrganizationCalendar.Today(timeProvider);
        var rows = await stock
            .Join(DistributionSourceFilter.Apply(db.ProductBatches, source, supplierId).Where(b => b.ExpiryDate == null || b.ExpiryDate >= today),
                s => s.BatchId, b => b.Id,
                (s, b) => new { s.ProductId, BatchId = b.Id, b.BatchNumber, b.ExpiryDate, b.CreatedAtUtc, b.UnitOfMeasureId, s.Quantity })
            .ToListAsync(ct);
        // UOM: each row carries its batch's unit (the client sums per (product, unit)).
        Dictionary<Guid, (string NameAr, bool AllowsFractions)> units = await db.UnitsOfMeasure.AsNoTracking()
            .ToDictionaryAsync(u => u.Id, u => (u.NameAr, u.AllowsFractions), ct);

        List<AvailableStockRow> items =
        [
            .. rows
                .OrderBy(r => r.ProductId)
                .ThenBy(r => r.ExpiryDate is null)
                .ThenBy(r => r.ExpiryDate)
                .ThenBy(r => r.CreatedAtUtc)
                .ThenBy(r => r.BatchId)
                .Select(r => new AvailableStockRow(r.ProductId, r.BatchId, r.BatchNumber, r.ExpiryDate, r.Quantity, r.UnitOfMeasureId,
                    units.TryGetValue(r.UnitOfMeasureId, out (string NameAr, bool AllowsFractions) u) ? u.NameAr : null, units.TryGetValue(r.UnitOfMeasureId, out (string NameAr, bool AllowsFractions) f) ? f.AllowsFractions : null)),
        ];

        return Result.Success<IReadOnlyList<AvailableStockRow>>(items);
    }
}
