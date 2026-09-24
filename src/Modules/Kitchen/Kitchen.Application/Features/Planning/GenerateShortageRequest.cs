using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Planning;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class GenerateShortageRequestValidator : AbstractValidator<GenerateShortageRequestCommand>
{
    public GenerateShortageRequestValidator() => RuleFor(c => c.PlanId).NotEmpty();
}

/// <summary>Kitchen.Plans.Approve. D-KIT-21: Approved-only. Reuses
/// <see cref="GetProductionPlanRequirementsHandler"/>'s own computation rather than duplicating it -
/// creates one Draft <c>MaterialRequest</c> (<c>SourcePlanId</c> set) with one line per ingredient
/// product whose shortfall is positive.</summary>
internal sealed class GenerateShortageRequestHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IQueryHandler<GetProductionPlanRequirementsQuery, IReadOnlyList<ProductionPlanRequirementItem>> requirementsHandler)
    : ICommandHandler<GenerateShortageRequestCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(GenerateShortageRequestCommand command, CancellationToken ct = default)
    {
        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == command.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure<Guid>(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Approved)
        {
            return Result.Failure<Guid>(PlanErrors.NotApproved);
        }

        Result<IReadOnlyList<ProductionPlanRequirementItem>> requirementsResult = await requirementsHandler.HandleAsync(new GetProductionPlanRequirementsQuery(plan.Id), ct);
        if (requirementsResult.IsFailure)
        {
            return Result.Failure<Guid>(requirementsResult.Error);
        }

        List<ProductionPlanRequirementItem> shortages = [.. requirementsResult.Value!.Where(r => r.ShortfallQty > 0)];
        if (shortages.Count == 0)
        {
            return Result.Failure<Guid>(PlanErrors.NoShortages);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmr_number_seq", "KMR", 6, ct);
        var request = MaterialRequest.Create(number, plan.KitchenId, plan.PlanDate, plan.Id);
        db.MaterialRequests.Add(request);

        foreach (ProductionPlanRequirementItem shortage in shortages)
        {
            db.MaterialRequestLines.Add(MaterialRequestLine.Create(request.Id, shortage.ProductId, shortage.ShortfallQty));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success(request.Id);
    }
}
