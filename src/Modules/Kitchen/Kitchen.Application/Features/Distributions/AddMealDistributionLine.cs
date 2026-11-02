using Beneficiaries.Contracts;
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
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Distributions;

internal sealed class AddMealDistributionLineValidator : AbstractValidator<AddMealDistributionLineCommand>
{
    public AddMealDistributionLineValidator()
    {
        RuleFor(c => c.DistributionId).NotEmpty();
        RuleFor(c => c.MealId).NotEmpty();
        RuleFor(c => c.Qty).GreaterThan(0);
    }
}

/// <summary>Kitchen.MealDistributions.Create (line management is part of editing a Draft, N8's own
/// asymmetry). A line's own <see cref="AddMealDistributionLineCommand.FamilyId"/> is checked
/// against the header's own Mode HERE, at the API boundary, so a mismatch returns a clean 400 -
/// never left to surface as an uncaught domain exception (the domain factory itself still asserts
/// the same invariant, as a backstop, not the primary check).
/// <para>
/// <b>KFIX-1/F7 - deliberately existence-only, no <c>IsActive</c> check.</b> A meal already
/// cooked into a real <c>MealBatch</c> must stay distributable even after its recipe is
/// deactivated - rejecting the distribution would strand real, physical food until it expires
/// into waste, which is worse than the review's own original "inactive meals accepted here" gap.
/// The inactive-meal rejection belongs upstream, at the point a FUTURE cook is planned
/// (<c>AddProductionPlanLine</c>, <c>GenerateProductionOrders</c>, <c>CreateProductionOrder</c>),
/// never at the point an already-produced batch is handed out.
/// </para>
/// <para>BS-A4: the line's beneficiary is checked here too (it used to be checked only at confirm), through
/// <c>FamilyLinkGuard</c>.</para>
/// </summary>
internal sealed class AddMealDistributionLineHandler(KitchenDbContext db, IKitchenContext kitchenContext, IFamilyDirectory beneficiaryDirectory)
    : ICommandHandler<AddMealDistributionLineCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(AddMealDistributionLineCommand command, CancellationToken ct = default)
    {
        MealDistribution? distribution = await db.MealDistributions.FirstOrDefaultAsync(d => d.Id == command.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure<Guid>(MealDistributionErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, distribution.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (distribution.Status != DocumentStatus.Draft)
        {
            return Result.Failure<Guid>(MealDistributionErrors.NotDraft);
        }

        if (distribution.Mode == MealDistributionMode.Beneficiaries && command.FamilyId is null)
        {
            return Result.Failure<Guid>(MealDistributionErrors.BeneficiaryRequired);
        }

        if (distribution.Mode == MealDistributionMode.Bulk && command.FamilyId is not null)
        {
            return Result.Failure<Guid>(MealDistributionErrors.BeneficiaryNotAllowed);
        }

        // BS-A4: a line naming a beneficiary goes through the link guard - it exists, it is active, and a concurrent
        // delete can't slip between this check and the insert (confirm still re-checks every line's beneficiary).
        if (command.FamilyId is Guid beneficiaryId)
        {
            switch (await FamilyLinkGuard.CheckAsync(db, beneficiaryDirectory, beneficiaryId, ct))
            {
                case FamilyLinkState.NotFound:
                    return Result.Failure<Guid>(MealDistributionErrors.BeneficiaryNotFound);
                case FamilyLinkState.Inactive:
                    return Result.Failure<Guid>(MealDistributionErrors.BeneficiaryInactive);
            }
        }

        bool mealExists = await db.Meals.AnyAsync(m => m.Id == command.MealId, ct);
        if (!mealExists)
        {
            return Result.Failure<Guid>(MealDistributionErrors.MealNotFound);
        }

        Result<MealDistributionLine> lineResult = MealDistributionLine.Create(distribution.Id, distribution.Mode, command.MealId, command.Qty, command.FamilyId).AddTo(db.MealDistributionLines);
        if (lineResult.IsFailure)
        {
            return lineResult.Error;
        }

        MealDistributionLine line = lineResult.Value!;

        distribution.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success(line.Id);
    }
}
