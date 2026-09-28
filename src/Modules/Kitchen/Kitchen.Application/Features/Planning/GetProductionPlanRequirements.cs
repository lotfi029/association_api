using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GetProductionPlanRequirementsValidator : AbstractValidator<GetProductionPlanRequirementsQuery>
{
    public GetProductionPlanRequirementsValidator() => RuleFor(q => q.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.View. D-KIT-21: requirements can be viewed in any plan status - only an
/// in-scope read check, never writable. D-KIT-14's own ceil rule, summed across every plan line
/// sharing an ingredient product; a <c>KitchenStock</c> lot already expired as of the plan's own
/// <see cref="ProductionPlan.PlanDate"/> is excluded from <c>AvailableQty</c> - an expired lot
/// counts as unavailable. KW-A: the arithmetic lives in <see cref="PlanShortageCalculator"/>,
/// unchanged, shared with release and re-request.</summary>
internal sealed class GetProductionPlanRequirementsHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : IQueryHandler<GetProductionPlanRequirementsQuery, IReadOnlyList<ProductionPlanRequirementItem>>
{
    public async Task<Result<IReadOnlyList<ProductionPlanRequirementItem>>> HandleAsync(GetProductionPlanRequirementsQuery query, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == query.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<IReadOnlyList<ProductionPlanRequirementItem>>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<ProductionPlanRequirementItem>>(scope.Error);
        }

        IReadOnlyList<ProductionPlanRequirementItem> items = await PlanShortageCalculator.RequirementsAsync(db, plan, null, OrganizationCalendar.Today(timeProvider), ct);
        return Result.Success(items);
    }
}
