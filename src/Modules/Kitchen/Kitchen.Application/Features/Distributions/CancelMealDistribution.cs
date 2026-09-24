using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Distributions;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Distributions;

internal sealed class CancelMealDistributionValidator : AbstractValidator<CancelMealDistributionCommand>
{
    public CancelMealDistributionValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MealDistributions.Cancel. D-KIT-19: Draft only.</summary>
internal sealed class CancelMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CancelMealDistributionCommand>
{
    public async Task<Result> HandleAsync(CancelMealDistributionCommand command, CancellationToken ct = default)
    {
        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(MealDistributionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, distribution.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MealDistributionErrors.NotDraft);
        }

        distribution.Cancel();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
