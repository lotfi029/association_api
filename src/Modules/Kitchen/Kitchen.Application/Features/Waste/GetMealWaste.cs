using BuildingBlocks.Messaging;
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

        List<MealWasteSummary> summaries = await waste
            .OrderByDescending(w => w.Number).ThenBy(w => w.Id)
            .Select(w => new MealWasteSummary(w.Id, w.Number, w.KitchenId, w.MealBatchId, w.Quantity, w.Reason.ToString(), w.EmployeeId))
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<MealWasteSummary>>(summaries);
    }
}
