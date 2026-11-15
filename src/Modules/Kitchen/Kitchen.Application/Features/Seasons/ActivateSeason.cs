using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Kitchen.Contracts.Seasons;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Kitchens;
using Kitchen.Domain.Seasons;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

internal sealed class ActivateSeasonValidator : AbstractValidator<ActivateSeasonCommand>
{
    public ActivateSeasonValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>
/// Kitchen.Seasons.Manage + the kitchen writable guard. SE-A1 (N6), one transaction: the kitchen must have
/// no other Active season (<c>Season.AlreadyActive</c>; the partial unique index
/// <c>UX_Seasons_Kitchen_Active</c> backs the check against a race - a 23505 there returns the same error at
/// once, the transaction being aborted); the season becomes Active; the kitchen is reactivated if it was
/// inactive; and <see cref="KitchenSeasonActivated"/> goes on the outbox so Inventory reactivates the
/// kitchen's store(s). No auto-activation on the start date - nothing starts by surprise.
/// </summary>
internal sealed class ActivateSeasonHandler(KitchenDbContext db, IKitchenContext kitchenContext, TimeProvider timeProvider)
    : ICommandHandler<ActivateSeasonCommand>
{
    public async Task<Result> HandleAsync(ActivateSeasonCommand command, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (season is null)
        {
            return Result.Failure(SeasonErrors.NotFound);
        }

        // KV2-RV (12): activating writes the kitchen row - take it FOR UPDATE first (never upgrade the guard's share lock).
        await KitchenRowLock.LockForUpdateAsync(db, season.KitchenId, ct);
        await db.Entry(season).ReloadAsync(ct);

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, season.KitchenId, ct, allowInactive: true);
        if (scope.IsFailure)
        {
            return scope;
        }

        // KV2: the season's own state first - a Closed or Cancelled season is refused for what it is, not for its neighbour.
        if (season.Status is SeasonStatus.Closed or SeasonStatus.Cancelled)
        {
            return Result.Failure(SeasonErrors.Closed);
        }

        bool otherActive = await db.Seasons.ApplyKitchenScope(kitchenContext)
            .AnyAsync(s => s.KitchenId == season.KitchenId && s.Id != season.Id && s.Status == SeasonStatus.Active, ct);
        if (otherActive)
        {
            return Result.Failure(SeasonErrors.AlreadyActive);
        }

        Result activated = season.Activate();
        if (activated.IsFailure)
        {
            return activated;
        }

        KitchenSite kitchen = await db.Kitchens.FirstAsync(k => k.Id == season.KitchenId, ct);
        if (!kitchen.IsActive)
        {
            kitchen.Activate();
        }

        db.Outbox().Enqueue(new KitchenSeasonActivated(Guid.CreateVersion7(), timeProvider.GetUtcNow(), season.KitchenId, season.Id));

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23505" } pg && pg.ConstraintName == "UX_Seasons_Kitchen_Active")
        {
            return Result.Failure(SeasonErrors.AlreadyActive);
        }

        return Result.Success();
    }
}
