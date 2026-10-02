using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Returns;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Returns;

internal sealed class GetMaterialReturnsValidator : AbstractValidator<GetMaterialReturnsQuery>
{
    public GetMaterialReturnsValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<DocumentStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid document status.");
}

internal sealed class GetMaterialReturnsHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialReturnsQuery, IReadOnlyList<MaterialReturnSummary>>
{
    public async Task<Result<IReadOnlyList<MaterialReturnSummary>>> HandleAsync(GetMaterialReturnsQuery query, CancellationToken ct = default)
    {
        IQueryable<KitchenMaterialReturn> returns = db.KitchenMaterialReturns.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            returns = returns.Where(r => r.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out DocumentStatus status))
        {
            returns = returns.Where(r => r.Status == status);
        }

        PagedList<MaterialReturnSummary> summaries = await returns
            .OrderByDescending(r => r.Number).ThenBy(r => r.Id)
            .Select(r => new MaterialReturnSummary(r.Id, r.Number, r.KitchenId, r.Status.ToString()))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<MaterialReturnSummary>>(summaries);
    }
}

internal sealed class GetMaterialReturnHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMaterialReturnQuery, MaterialReturnDetail>
{
    public async Task<Result<MaterialReturnDetail>> HandleAsync(GetMaterialReturnQuery query, CancellationToken ct = default)
    {
        KitchenMaterialReturn? materialReturn = await db.KitchenMaterialReturns.FirstOrDefaultAsync(r => r.Id == query.Id, ct);
        if (materialReturn is null)
        {
            return Result.Failure<MaterialReturnDetail>(MaterialReturnErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, materialReturn.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MaterialReturnDetail>(scope.Error);
        }

        List<MaterialReturnLineDetail> lines = await db.KitchenMaterialReturnLines
            .Where(l => l.ReturnId == materialReturn.Id)
            .Select(l => new MaterialReturnLineDetail(l.Id, l.ProductId, l.SourceBatchId, l.WarehouseId, l.Quantity))
            .ToListAsync(ct);

        return Result.Success(new MaterialReturnDetail(materialReturn.Id, materialReturn.Number, materialReturn.KitchenId, materialReturn.Status.ToString(), lines));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetMaterialReturnsPagingValidator : AbstractValidator<GetMaterialReturnsQuery>
{
    public GetMaterialReturnsPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
