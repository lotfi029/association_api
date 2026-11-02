using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Planning;
using Kitchen.Domain.Planning;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using SharedKernel;

namespace Kitchen.Application.Features.Planning;

internal sealed class CreateProductionPlanValidator : AbstractValidator<CreateProductionPlanCommand>
{
    public CreateProductionPlanValidator() => RuleFor(c => c.KitchenId).NotEmpty();
}

/// <summary>Kitchen.Plans.Create. Header only, Draft - lines are added separately.</summary>
internal sealed class CreateProductionPlanHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CreateProductionPlanCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateProductionPlanCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, command.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        string number = await DocumentNumbering.NextAsync(db, "kpl_number_seq", "KPL", 6, ct);
        Result<ProductionPlan> planResult = ProductionPlan.Create(number, command.KitchenId, command.PlanDate);
        if (planResult.IsFailure)
        {
            return planResult.Error;
        }

        ProductionPlan plan = planResult.Value!;

        db.ProductionPlans.Add(plan);
        await db.SaveChangesAsync(ct);
        return Result.Success(plan.Id);
    }
}
