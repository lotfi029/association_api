using BuildingBlocks.Messaging;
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

internal sealed class RemoveProductionPlanLineValidator : AbstractValidator<RemoveProductionPlanLineCommand>
{
    public RemoveProductionPlanLineValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Plans.Update. Draft-only. A real hard delete, the same BR-007 exception as
/// every other Draft line in this module.</summary>
internal sealed class RemoveProductionPlanLineHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<RemoveProductionPlanLineCommand>
{
    public async Task<Result> HandleAsync(RemoveProductionPlanLineCommand command, CancellationToken ct = default)
    {
        ProductionPlanLine? line = await db.ProductionPlanLines.FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return Result.Failure(PlanErrors.LineNotFound);
        }

        ProductionPlan? plan = await db.ProductionPlans.FirstOrDefaultAsync(p => p.Id == line.PlanId, ct);
        if (plan is null)
        {
            return Result.Failure(PlanErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, plan.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (plan.Status != ProductionPlanStatus.Draft)
        {
            return Result.Failure(PlanErrors.NotDraft);
        }

        db.ProductionPlanLines.Remove(line);
        plan.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
