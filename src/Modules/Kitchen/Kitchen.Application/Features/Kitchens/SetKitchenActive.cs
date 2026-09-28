using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts.Kitchens;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Seasons;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Kitchens;

internal sealed class SetKitchenActiveValidator : AbstractValidator<SetKitchenActiveCommand>
{
    public SetKitchenActiveValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.Kitchens.ChangeStatus. Org-wide administration, unscoped - same reasoning as
/// <see cref="CreateKitchenHandler"/>.</summary>
internal sealed class SetKitchenActiveHandler(KitchenDbContext db) : ICommandHandler<SetKitchenActiveCommand>
{
    public async Task<Result> HandleAsync(SetKitchenActiveCommand command, CancellationToken ct = default)
    {
        KitchenSite? kitchen = await db.Kitchens.FirstOrDefaultAsync(k => k.Id == command.Id, ct);
        if (kitchen is null)
        {
            return Result.Failure(KitchenErrors.NotFound);
        }

        if (command.IsActive)
        {
            kitchen.Activate();
        }
        else
        {
            // SE-A1 (N9): a kitchen with an Active season is closed through its season (close check,
            // then close) - deactivating it directly would strand the season's open documents.
            if (await SeasonStamping.ActiveSeasonIdAsync(db, kitchen.Id, ct) is not null)
            {
                return Result.Failure(KitchenErrors.HasActiveSeason);
            }

            kitchen.Deactivate();
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
