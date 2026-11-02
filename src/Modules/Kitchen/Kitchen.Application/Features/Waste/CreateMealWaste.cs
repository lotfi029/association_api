using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Waste;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Meals;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Waste;

internal sealed class CreateMealWasteValidator : AbstractValidator<CreateMealWasteCommand>
{
    public CreateMealWasteValidator()
    {
        RuleFor(c => c.MealBatchId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
        RuleFor(c => c.Reason).Must(r => EnumInput.TryParseDefined<MealWasteReason>(r, out _))
            .WithMessage("'Reason' must be a valid waste reason.");
        RuleFor(c => c.Notes).MaximumLength(500);
    }
}

/// <summary>Kitchen.MealWaste.Create. Confirmed as soon as it is created - no Draft state.
/// Always carries a real <c>EmployeeId</c> (the automatic <c>MealExpiryWriteOffJob</c>, K8, is the
/// only system-authored path). A single conditional decrement - no pre-check-then-decrement split
/// needed the way Production/Distribution's own all-or-nothing multi-line shape does, since this
/// writes exactly one line.</summary>
internal sealed class CreateMealWasteHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CreateMealWasteCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateMealWasteCommand command, CancellationToken ct = default)
    {
        MealBatch? batch = await db.MealBatches.FirstOrDefaultAsync(b => b.Id == command.MealBatchId, ct);
        if (batch is null)
        {
            return Result.Failure<Guid>(MealWasteErrors.BatchNotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, batch.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        Result season = await SeasonGuard.RequireActiveAsync(db, batch.KitchenId, ct);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        // KFIX-1/F5: meals are whole servings - a fractional RemainingQty from here would
        // otherwise reach ConfirmMealDistribution's own allocator, which floors its working
        // remaining dictionary as a defence but should never need to.
        if (command.Quantity != Math.Floor(command.Quantity))
        {
            return Result.Failure<Guid>(MealWasteErrors.QuantityMustBeWhole);
        }

        EnumInput.TryParseDefined(command.Reason, out MealWasteReason reason);
        var employeeId = Guid.Parse(currentUser.UserId!);

        bool decremented = await MealStockEngine.TryDecrementAsync(db, batch.Id, command.Quantity, ct);
        if (!decremented)
        {
            return Result.Failure<Guid>(MealWasteErrors.InsufficientStock);
        }

        string number = await DocumentNumbering.NextAsync(db, "kmx_number_seq", "KMX", 6, ct);
        Result<MealWaste> wasteResult = MealWaste.Create(number, batch.KitchenId, batch.Id, command.Quantity, reason, command.Notes, employeeId).AddTo(db.MealWaste);
        if (wasteResult.IsFailure)
        {
            return wasteResult.Error;
        }

        MealWaste waste = wasteResult.Value!;

        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        MealLedgerWriter.Record(db, batch.Id, -command.Quantity, MealTransactionType.Wasted, now, nameof(MealWaste), waste.Id, employeeId);

        await db.SaveChangesAsync(ct);
        return Result.Success(waste.Id);
    }
}
