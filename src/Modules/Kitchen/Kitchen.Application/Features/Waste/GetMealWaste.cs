using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Waste;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Waste;

internal sealed class GetMealWasteHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetMealWasteQuery, IReadOnlyList<MealWasteSummary>>
{
    public async Task<Result<IReadOnlyList<MealWasteSummary>>> HandleAsync(GetMealWasteQuery query, CancellationToken ct = default)
    {
        IQueryable<MealWaste> waste = db.MealWaste.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            waste = waste.Where(w => w.KitchenId == kitchenId);
        }

        PagedList<MealWasteSummary> summaries = await waste
            .OrderByDescending(w => w.Number).ThenBy(w => w.Id)
            .Select(w => new MealWasteSummary(w.Id, w.Number, w.KitchenId, w.MealBatchId, w.Quantity, w.Reason.ToString(), w.EmployeeId))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<MealWasteSummary>>(summaries);
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetMealWastePagingValidator : AbstractValidator<GetMealWasteQuery>
{
    public GetMealWastePagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
