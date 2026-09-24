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

internal sealed class RemoveMealDistributionLineValidator : AbstractValidator<RemoveMealDistributionLineCommand>
{
    public RemoveMealDistributionLineValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MealDistributions.Create. A real hard delete, the same BR-007 exception as
/// every other Draft line in this module.</summary>
internal sealed class RemoveMealDistributionLineHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<RemoveMealDistributionLineCommand>
{
    public async Task<Result> HandleAsync(RemoveMealDistributionLineCommand command, CancellationToken ct = default)
    {
        MealDistributionLine? line = await db.MealDistributionLines.FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return Result.Failure(MealDistributionErrors.LineNotFound);
        }

        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == line.DistributionId, ct);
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

        db.MealDistributionLines.Remove(line);
        distribution.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
