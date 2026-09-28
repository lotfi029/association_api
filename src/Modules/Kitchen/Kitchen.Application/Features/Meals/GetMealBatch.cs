using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Meals;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Meals;

internal sealed class GetMealBatchValidator : AbstractValidator<GetMealBatchQuery>
{
    public GetMealBatchValidator() => RuleFor(q => q.Id).NotEmpty();
}

/// <summary>Kitchen.Stock.View. KFIX-1/F2. Unscoped fetch by id, then
/// <see cref="KitchenScopeGuard.EnsureKitchenInScopeAsync"/> - out-of-scope is 404, never
/// 403, matching every other by-id read in this module.</summary>
internal sealed class GetMealBatchHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider, Suppliers.Contracts.ISupplierDirectory suppliers, ICurrentUser currentUser)
    : IQueryHandler<GetMealBatchQuery, MealBatchSummary>
{
    public async Task<Result<MealBatchSummary>> HandleAsync(GetMealBatchQuery query, CancellationToken ct = default)
    {
        MealBatch? batch = await db.MealBatches.FirstOrDefaultAsync(b => b.Id == query.Id, ct);
        if (batch is null)
        {
            return Result.Failure<MealBatchSummary>(MealBatchErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, batch.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<MealBatchSummary>(scope.Error);
        }

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        return Result.Success(new MealBatchSummary(
            batch.Id, batch.KitchenId, batch.MealId, batch.ProductionOrderId, batch.ProducedAtUtc, batch.UseByUtc,
            batch.ProducedQty, batch.RemainingQty, currentUser.HasPermission(KitchenPermissions.Costing.View) ? batch.UnitCost : null, batch.IsPartiallyValued, batch.UseByUtc <= now, // FIX-2 (D2)
            batch.SponsorSupplierId, Sponsors.Name(await Sponsors.NamesAsync(suppliers, [batch.SponsorSupplierId], ct), batch.SponsorSupplierId)));
    }
}
