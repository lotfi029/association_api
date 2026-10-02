using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Returns;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Returns;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Returns;

/// <summary>INV-FIX-4/M4: an undefined <c>Status</c> string used to be silently treated as "no
/// filter" (the handler's own <c>Enum.TryParse</c> guard just skipped applying the Where) rather
/// than rejected - a typo'd status returned every return instead of a 400.</summary>
internal sealed class GetReturnsValidator : AbstractValidator<GetReturnsQuery>
{
    public GetReturnsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<ReturnStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid return status.");
}

internal sealed class GetReturnsHandler(InventoryDbContext db, IWarehouseContext warehouseContext)
    : IQueryHandler<GetReturnsQuery, IReadOnlyList<ReturnSummary>>
{
    public async Task<Result<IReadOnlyList<ReturnSummary>>> HandleAsync(GetReturnsQuery query, CancellationToken ct = default)
    {
        IQueryable<StockReturn> returns = db.StockReturns.ApplyWarehouseScope(warehouseContext)
            .ApplyWarehouseFilter(query.WarehouseId, db.Warehouses, query.Kind)
            .ApplySupplierFilter(query.SupplierId);

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out ReturnStatus status))
        {
            returns = returns.Where(r => r.Status == status);
        }

        PagedList<ReturnSummary> summaries = await returns
            .OrderByDescending(r => r.ReturnNumber).ThenBy(r => r.Id)
            .Select(r => new ReturnSummary(
                r.Id, r.ReturnNumber, r.Direction.ToString(), r.BeneficiaryId, r.SupplierId, r.WarehouseId,
                r.ReturnDate, r.Status.ToString(), r.Reason, r.Notes))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<ReturnSummary>>(summaries);
    }
}

internal sealed class GetReturnHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : IQueryHandler<GetReturnQuery, ReturnDetail>
{
    public async Task<Result<ReturnDetail>> HandleAsync(GetReturnQuery query, CancellationToken ct = default)
    {
        StockReturn? stockReturn = await db.StockReturns.FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (stockReturn is null)
        {
            return Result.Failure<ReturnDetail>(ReturnErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseInScopeAsync(db, warehouseContext, stockReturn.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ReturnDetail>(scope.Error);
        }

        List<ReturnItemDetail> items = await db.StockReturnItems
            .Where(i => i.ReturnId == stockReturn.Id)
            .Select(i => new ReturnItemDetail(i.Id, i.ProductId, i.BatchId, i.Quantity))
            .ToListAsync(ct);

        return Result.Success(new ReturnDetail(
            stockReturn.Id, stockReturn.ReturnNumber, stockReturn.Direction.ToString(), stockReturn.BeneficiaryId, stockReturn.SupplierId,
            stockReturn.WarehouseId, stockReturn.ReturnDate, stockReturn.Status.ToString(), stockReturn.Reason, stockReturn.PerformedByEmployeeId,
            stockReturn.SourceDistributionId, stockReturn.ConfirmedByEmployeeId, stockReturn.CancelledByEmployeeId, stockReturn.CancelReason,
            stockReturn.Notes, items));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetReturnsPagingValidator : AbstractValidator<GetReturnsQuery>
{
    public GetReturnsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
