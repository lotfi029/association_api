using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Pagination;
using BuildingBlocks.Validation;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GetProductionPlansValidator : AbstractValidator<GetProductionPlansQuery>
{
    public GetProductionPlansValidator() =>
        RuleFor(q => q.Status).Must(s => EnumInput.TryParseDefined<ProductionPlanStatus>(s, out _)).When(q => q.Status is not null)
            .WithMessage("'Status' must be a valid plan status.");
}

internal sealed class GetProductionPlansHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionPlansQuery, IReadOnlyList<ProductionPlanSummary>>
{
    public async Task<Result<IReadOnlyList<ProductionPlanSummary>>> HandleAsync(GetProductionPlansQuery query, CancellationToken ct = default)
    {
        IQueryable<ProductionPlan> plans = db.ProductionPlans.ApplyKitchenScope(kitchenContext);

        if (query.KitchenId is { } kitchenId)
        {
            plans = plans.Where(p => p.KitchenId == kitchenId);
        }

        if (query.Status is not null && EnumInput.TryParseDefined(query.Status, out ProductionPlanStatus status))
        {
            plans = plans.Where(p => p.Status == status);
        }

        PagedList<ProductionPlanSummary> summaries = await plans
            .OrderByDescending(p => p.Number).ThenBy(p => p.Id)
            .Select(p => new ProductionPlanSummary(p.Id, p.Number, p.KitchenId, p.PlanDate, p.Status.ToString()))
            .ToPagedListAsync(query.Page, query.PageSize, ct); // RV6: optional paging (review decision 5)

        return Result.Success<IReadOnlyList<ProductionPlanSummary>>(summaries);
    }
}

internal sealed class GetProductionPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : IQueryHandler<GetProductionPlanQuery, ProductionPlanDetail>
{
    public async Task<Result<ProductionPlanDetail>> HandleAsync(GetProductionPlanQuery query, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == query.Id, ct);
        if (plan is null)
        {
            return Result.Failure<ProductionPlanDetail>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenInScopeAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<ProductionPlanDetail>(scope.Error);
        }

        // KW-A (K8): each line carries its live (non-Cancelled) order - the plan's "outputs".
        IQueryable<Domain.Production.ProductionOrder> liveOrders = db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.Status != ProductionOrderStatus.Cancelled);
        var rows = await db.ProductionPlanLines
            .Where(l => l.PlanId == plan.Id)
            .Select(l => new
            {
                l.Id,
                l.MealId,
                l.PlannedServings,
                Order = liveOrders.Where(o => o.PlanLineId == l.Id).Select(o => new { o.Id, o.Number, o.Status }).FirstOrDefault(),
            })
            .ToListAsync(ct);

        List<ProductionPlanLineDetail> lines =
        [
            .. rows.Select(r => new ProductionPlanLineDetail(
                r.Id, r.MealId, r.PlannedServings, r.Order?.Id, r.Order?.Number, r.Order?.Status.ToString())),
        ];

        // FIX-1 (A5/D1): the user closes a plan whose orders are all settled (auto-close only follows a Produce).
        Guid[] lineIds = [.. rows.Select(r => r.Id)];
        List<ProductionOrderStatus> orderStatuses = await db.ProductionOrders.ApplyKitchenScope(kitchenContext)
            .Where(o => o.PlanLineId != null && lineIds.Contains(o.PlanLineId!.Value))
            .Select(o => o.Status)
            .ToListAsync(ct);
        bool canClose = plan.Status == ProductionPlanStatus.Approved && orderStatuses.Count > 0
            && orderStatuses.All(s => s is ProductionOrderStatus.Produced or ProductionOrderStatus.Cancelled);

        return Result.Success(new ProductionPlanDetail(plan.Id, plan.Number, plan.KitchenId, plan.PlanDate, plan.Status.ToString(), lines, canClose));
    }
}

/// <summary>RV6 (review decision 5): optional page/pageSize - absent means the whole list.</summary>
internal sealed class GetProductionPlansPagingValidator : AbstractValidator<GetProductionPlansQuery>
{
    public GetProductionPlansPagingValidator() => this.ApplyOptionalPagingRules(q => q.Page, q => q.PageSize);
}
