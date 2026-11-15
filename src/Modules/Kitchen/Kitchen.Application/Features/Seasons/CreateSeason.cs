using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

internal sealed class CreateSeasonValidator : AbstractValidator<CreateSeasonCommand>
{
    public CreateSeasonValidator()
    {
        RuleFor(c => c.KitchenId).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الموسم مطلوب.").MaximumLength(150);
    }
}

/// <summary>Kitchen.Seasons.Manage + the kitchen writable guard. SE-A1 (N5): a new season is Planned;
/// <c>SEA_0001</c> numbering; end ≥ start (<c>Season.InvalidDates</c>). A season may be planned for an
/// inactive kitchen - activating it reactivates the kitchen (N6).</summary>
internal sealed class CreateSeasonHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<CreateSeasonCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateSeasonCommand command, CancellationToken ct = default)
    {
        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, command.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        if (command.EndDate < command.StartDate)
        {
            return Result.Failure<Guid>(SeasonErrors.InvalidDates);
        }

        string code = await DocumentNumbering.NextAsync(db, "sea_number_seq", "SEA", 4, ct);
        Result<Season> season = Season.Create(code, command.NameAr.Trim(), command.KitchenId, command.StartDate, command.EndDate);
        if (season.IsFailure)
        {
            return Result.Failure<Guid>(season.Error);
        }

        season.Value!.SetDescription(command.Description);
        db.Seasons.Add(season.Value!);
        await db.SaveChangesAsync(ct);
        return Result.Success(season.Value!.Id);
    }
}

internal sealed class UpdateSeasonValidator : AbstractValidator<UpdateSeasonCommand>
{
    public UpdateSeasonValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.NameAr).NotEmpty().WithMessage("اسم الموسم مطلوب.").MaximumLength(150);
    }
}

/// <summary>Kitchen.Seasons.Manage + the kitchen writable guard. Planned only (<c>Season.NotPlanned</c>).</summary>
internal sealed class UpdateSeasonHandler(KitchenDbContext db, IKitchenContext kitchenContext) : ICommandHandler<UpdateSeasonCommand>
{
    public async Task<Result> HandleAsync(UpdateSeasonCommand command, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (season is null)
        {
            return Result.Failure(SeasonErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope;
        }

        Result updated = season.Update(command.NameAr.Trim(), command.StartDate, command.EndDate);
        if (updated.IsFailure)
        {
            return updated;
        }

        season.SetDescription(command.Description);

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
