using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Adjustments;
using Inventory.Domain.Adjustments;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Adjustments;

/// <summary>INV-FIX-4/M4.</summary>
internal sealed class GetAdjustmentsValidator : AbstractValidator<GetAdjustmentsQuery>
{
    public GetAdjustmentsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<AdjustmentStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid adjustment status.");
}

internal sealed class GetAdjustmentsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetAdjustmentsQuery, IReadOnlyList<AdjustmentSummary>>
{
    public async Task<Result<IReadOnlyList<AdjustmentSummary>>> HandleAsync(GetAdjustmentsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockAdjustment> adjustments = db.StockAdjustments.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .ApplySupplierFilter(db, query.SupplierId);

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out AdjustmentStatus status))
        {
            adjustments = adjustments.Where(a => a.Status == status);
        }

        PagedList<AdjustmentSummary> summaries = await adjustments
            .OrderByDescending(a => a.AdjustmentNumber).ThenBy(a => a.Id)
            .Select(a => new AdjustmentSummary(
                a.Id, a.AdjustmentNumber, a.WarehouseId, a.AdjustmentDate, a.Status.ToString(),
                a.Reason.ToString(), a.ReasonText, a.CreatedByEmployeeId, a.ConfirmedByEmployeeId))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<AdjustmentSummary>>(summaries);
    }
}

internal sealed class GetAdjustmentHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetAdjustmentQuery, AdjustmentDetail>
{
    public async Task<Result<AdjustmentDetail>> HandleAsync(GetAdjustmentQuery query, CancellationToken ct = default)
    {
        StockAdjustment? adjustment = await db.StockAdjustments.FirstOrDefaultAsync(a => a.Id == query.Id, ct);
        if (adjustment is null)
        {
            return Result.Failure<AdjustmentDetail>(AdjustmentErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, adjustment.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<AdjustmentDetail>(scope.Error);
        }

        List<AdjustmentItemDetail> items = await db.StockAdjustmentItems
            .Where(i => i.AdjustmentId == adjustment.Id)
            .Select(i => new AdjustmentItemDetail(i.Id, i.ProductId, i.BatchId, i.SystemQuantity, i.CountedQuantity))
            .ToListAsync(ct);

        return Result.Success(new AdjustmentDetail(
            adjustment.Id, adjustment.AdjustmentNumber, adjustment.WarehouseId, adjustment.AdjustmentDate, adjustment.Status.ToString(),
            adjustment.Reason.ToString(), adjustment.ReasonText, adjustment.CreatedByEmployeeId, adjustment.ConfirmedByEmployeeId, items));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetAdjustmentsPagingValidator : AbstractValidator<GetAdjustmentsQuery>
{
    public GetAdjustmentsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
