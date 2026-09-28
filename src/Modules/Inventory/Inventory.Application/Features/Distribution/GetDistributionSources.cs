using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;
using Suppliers.Contracts;

namespace Inventory.Application.Features.Distribution;

internal sealed class GetDistributionSourcesValidator : AbstractValidator<GetDistributionSourcesQuery>
{
    public GetDistributionSourcesValidator() => RuleFor(q => q.WarehouseId).NotEmpty();
}

/// <summary>Inventory.Distributions.View. DS-A (A5): the sources with stock above zero in one
/// warehouse, from <c>ProductBatch.SupplierId</c> - suppliers and donors first, by name (names from
/// <see cref="ISupplierDirectory"/>), then the association's own unattributed stock last. Scope-checked
/// on the warehouse first (the existing guard's own 404 for an out-of-scope warehouse).</summary>
internal sealed class GetDistributionSourcesHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ISupplierDirectory suppliers, TimeProvider timeProvider)
    : IQueryHandler<GetDistributionSourcesQuery, IReadOnlyList<DistributionSourceItem>>
{
    public const string AssociationNameAr = "مخزون الجمعية (بدون مورد)";

    public async Task<Result<IReadOnlyList<DistributionSourceItem>>> HandleAsync(GetDistributionSourcesQuery query, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, query.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<DistributionSourceItem>>(scope.Error);
        }

        // KS-A1 (S4): a kitchen store is never a distribution source.
        if (await db.Warehouses.AnyAsync(w => w.Id == query.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<IReadOnlyList<DistributionSourceItem>>(Domain.Errors.DistributionErrors.WarehouseIsKitchenStore);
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

        List<DistributionSourceItem> items =
        [
            .. groups
                .Where(g => g.SupplierId is not null)
                .Select(g =>
                {
                    SupplierRef? supplier = names.GetValueOrDefault(g.SupplierId!.Value);
                    return new DistributionSourceItem(
                        nameof(DistributionSource.Supplier), g.SupplierId, supplier?.NameAr ?? g.SupplierId.ToString()!,
                        supplier?.SupplierType, g.Quantity, g.Products);
                })
                .OrderBy(i => i.NameAr, StringComparer.Ordinal).ThenBy(i => i.SupplierId),
            .. groups
                .Where(g => g.SupplierId is null)
                .Select(g => new DistributionSourceItem(nameof(DistributionSource.Association), null, AssociationNameAr, null, g.Quantity, g.Products)),
        ];

        return Result.Success<IReadOnlyList<DistributionSourceItem>>(items);
    }
}

internal sealed class GetDistributionAvailableStockValidator : AbstractValidator<GetDistributionAvailableStockQuery>
{
    public GetDistributionAvailableStockValidator()
    {
        RuleFor(q => q.WarehouseId).NotEmpty();
        RuleFor(q => q.Source).Must(DistributionSourceRules.IsValid).WithMessage("مصدر الصرف غير صالح.");
        RuleFor(q => q.SupplierId).NotNull().When(q => DistributionSourceRules.IsSupplier(q.Source))
            .WithMessage("يجب اختيار المورد أو المتبرع عند الصرف من مورد.");
        RuleFor(q => q.SupplierId).Null().When(q => DistributionSourceRules.IsValid(q.Source) && !DistributionSourceRules.IsSupplier(q.Source))
            .WithMessage("لا يُحدَّد مورد إلا عند اختيار مصدر «مورد / متبرع».");
    }
}

/// <summary>Inventory.Distributions.View. DS-A (A6): batch-level rows with stock above zero in the
/// warehouse, filtered by the source rule (<see cref="DistributionSourceFilter"/>), FEFO-ordered (expiry
/// first, no-expiry last, then the batch's age). The client sums them per product for the line picker
/// and uses the rows as the override-batch options.</summary>
internal sealed class GetDistributionAvailableStockHandler(InventoryDbContext db, IWarehouseContext warehouseContext, TimeProvider timeProvider)
    : IQueryHandler<GetDistributionAvailableStockQuery, IReadOnlyList<AvailableStockRow>>
{
    public async Task<Result<IReadOnlyList<AvailableStockRow>>> HandleAsync(GetDistributionAvailableStockQuery query, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, query.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<AvailableStockRow>>(scope.Error);
        }

        // KS-A1 (S4): a kitchen store is never a distribution source.
        if (await db.Warehouses.AnyAsync(w => w.Id == query.WarehouseId && w.KitchenId != null, ct))
        {
            return Result.Failure<IReadOnlyList<AvailableStockRow>>(Domain.Errors.DistributionErrors.WarehouseIsKitchenStore);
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
                (s, b) => new { s.ProductId, BatchId = b.Id, b.BatchNumber, b.ExpiryDate, b.CreatedAtUtc, s.Quantity })
            .ToListAsync(ct);

        List<AvailableStockRow> items =
        [
            .. rows
                .OrderBy(r => r.ProductId)
                .ThenBy(r => r.ExpiryDate is null)
                .ThenBy(r => r.ExpiryDate)
                .ThenBy(r => r.CreatedAtUtc)
                .ThenBy(r => r.BatchId)
                .Select(r => new AvailableStockRow(r.ProductId, r.BatchId, r.BatchNumber, r.ExpiryDate, r.Quantity)),
        ];

        return Result.Success<IReadOnlyList<AvailableStockRow>>(items);
    }
}
