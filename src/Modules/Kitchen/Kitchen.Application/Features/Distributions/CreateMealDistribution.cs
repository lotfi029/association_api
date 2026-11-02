using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Distributions;
using Kitchen.Domain.Distributions;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using SharedKernel;

namespace Kitchen.Application.Features.Distributions;

internal sealed class CreateMealDistributionValidator : AbstractValidator<CreateMealDistributionCommand>
{
    public CreateMealDistributionValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.Mode).Must(m => EnumInput.TryParseDefined<MealDistributionMode>(m, out _))
            .WithMessage("'Mode' must be a valid distribution mode.");
        RuleFor(c => c.RecipientNote).NotEmpty().When(c => EnumInput.TryParseDefined(c.Mode, out MealDistributionMode mode) && mode == MealDistributionMode.Bulk)
            .WithMessage("سبب أو ملاحظة المستلم مطلوبة لتوزيع جماعي.");
    }
}

/// <summary>Kitchen.MealDistributions.Create. Header only, Draft - lines are added separately.</summary>
internal sealed class CreateMealDistributionHandler(KitchenDbContext db, IKitchenContext kitchenContext)
    : ICommandHandler<CreateMealDistributionCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealDistributionCommand command, CancellationToken ct = default)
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

        EnumInput.TryParseDefined(command.Mode, out MealDistributionMode mode);
        string number = await DocumentNumbering.NextAsync(db, "kmd_number_seq", "KMD", 6, ct);

        Result<MealDistribution> distributionResult = MealDistribution.Create(number, command.KitchenId, command.Date, mode, command.RecipientNote).AddTo(db.MealDistributions);
        if (distributionResult.IsFailure)
        {
            return distributionResult.Error;
        }

        MealDistribution distribution = distributionResult.Value!;
        await db.SaveChangesAsync(ct);
        return Result.Success(distribution.Id);
    }
}
