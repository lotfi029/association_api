using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Kitchen.Contracts.Events;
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
internal sealed class SetKitchenActiveHandler(KitchenDbContext db, TimeProvider time) : ICommandHandler<SetKitchenActiveCommand>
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
            // RV4 (KIT-L1): reopening a kitchen means a new season (SE-A1 E2) - ActivateSeason reactivates the
            // kitchen and its store(s). Flipping the flag alone reopened a kitchen with no season and an inactive
            // store, past FIX-1 A8's inactive-kitchen gate.
            if (!kitchen.IsActive && await SeasonGuard.ActiveSeasonIdAsync(db, kitchen.Id, ct) is null)
            {
                return Result.Failure(SeasonErrors.NoActiveSeason);
            }

            kitchen.Activate();
        }
        else
        {
            // SE-A1 (N9): a kitchen with an Active season is closed through its season (close check,
            // then close) - deactivating it directly would strand the season's open documents.
            if (await SeasonGuard.ActiveSeasonIdAsync(db, kitchen.Id, ct) is not null)
            {
                return Result.Failure(KitchenErrors.HasActiveSeason);
            }

            kitchen.Deactivate();
            // KV2-RV (29): the store follows its kitchen (the handler uses only the kitchen id; there is no season to name).
            db.Outbox().Enqueue(new KitchenSeasonClosed(Guid.CreateVersion7(), time.GetUtcNow(), kitchen.Id, Guid.Empty));
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
