using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Inventory.Contracts;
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
using SharedKernel;

namespace Kitchen.Application.Features.Seasons;

/// <summary>Kitchen.Seasons.View + the kitchen scope guard. SE-A1 (N7): the blockers, each with its way
/// out (<see cref="SeasonCloseCheckBuilder"/>). Only an Active season can be closed, so any other status
/// reports <c>CanClose = false</c> with the list still computed (it describes the kitchen).</summary>
internal sealed class GetSeasonCloseCheckHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products)
    : IQueryHandler<GetSeasonCloseCheckQuery, SeasonCloseCheck>
{
    public async Task<Result<SeasonCloseCheck>> HandleAsync(GetSeasonCloseCheckQuery query, CancellationToken ct = default)
    {
        Season? season = await db.Seasons.ApplyKitchenScope(kitchenContext).AsNoTracking().FirstOrDefaultAsync(s => s.Id == query.Id, ct);
        if (season is null)
        {
            return Result.Failure<SeasonCloseCheck>(SeasonErrors.NotFound);
        }

        // RV4 (KIT-L2): lock the kitchen row FOR UPDATE before the close check. A plan or order created in a
        // transaction that read the kitchen before the close committed used to land on the now-inactive kitchen,
        // stamped with the closed season and missing from the frozen R2. User writes hold the row FOR SHARE
        // (EnsureKitchenWritableAsync), so the close waits for them, and they wait for the close.
        await KitchenRowLock.LockForUpdateAsync(db, season.KitchenId, ct);

        IReadOnlyList<SeasonCloseBlocker> blockers = await SeasonCloseCheckBuilder.BuildAsync(db, kitchenContext, stores, products, season.KitchenId, ct);
        return Result.Success(new SeasonCloseCheck(season.Id, season.Status == SeasonStatus.Active && blockers.Count == 0, blockers));
    }
}

internal sealed class CloseSeasonValidator : AbstractValidator<CloseSeasonCommand>
{
    public CloseSeasonValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Notes).MaximumLength(1000);
    }
}

/// <summary>
/// Kitchen.Seasons.Manage + the kitchen writable guard. SE-A1 (N8), one transaction: the close check must be
/// empty (409 <c>Season.CloseBlocked</c> with the blockers in <c>extensions.blockers</c>); the season is
/// Closed; <b>the kitchen is deactivated</b>; <see cref="KitchenSeasonClosed"/> goes on the outbox so
/// Inventory deactivates the kitchen's store(s). <c>KitchenStaff</c> rows are kept. With no Active season
/// the kitchen can create no new documents (<c>Season.NoActiveSeason</c>). The R2 snapshot is SE-A3's (F9).
/// </summary>
internal sealed class CloseSeasonHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStoreStockReader stores, IProductDirectory products,
    ICurrentUser currentUser, TimeProvider timeProvider, IBatchDirectory batches, IUnitCostEstimator estimator,
    Suppliers.Contracts.ISupplierDirectory suppliers, ISeasonInventoryReader seasonInventory,
    Kitchen.Contracts.Costing.IIngredientValueSource values, Hr.Contracts.IEmployeeDirectory employees)
    : ICommandHandler<CloseSeasonCommand>
{
    public async Task<Result> HandleAsync(CloseSeasonCommand command, CancellationToken ct = default)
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

        if (season.Status != SeasonStatus.Active)
        {
            return Result.Failure(season.Status == SeasonStatus.Closed ? SeasonErrors.Closed : SeasonErrors.NotActive);
        }

        IReadOnlyList<SeasonCloseBlocker> blockers = await SeasonCloseCheckBuilder.BuildAsync(db, kitchenContext, stores, products, season.KitchenId, ct);
        if (blockers.Count > 0)
        {
            return Result.Failure(SeasonErrors.CloseBlocked([.. blockers.Cast<object>()]));
        }

        Guid? employeeId = Guid.TryParse(currentUser.UserId, out Guid id) ? id : null;
        Result closed = season.Close(timeProvider.GetUtcNow().UtcDateTime, employeeId, command.Notes?.Trim());
        if (closed.IsFailure)
        {
            return closed;
        }

        KitchenSite kitchen = await db.Kitchens.FirstAsync(k => k.Id == season.KitchenId, ct);
        kitchen.Deactivate();
        db.Outbox().Enqueue(new KitchenSeasonClosed(Guid.CreateVersion7(), timeProvider.GetUtcNow(), season.KitchenId, season.Id));
        await db.SaveChangesAsync(ct);

        // SE-A3 (F9): freeze R2 in the same transaction - later sponsor or price edits never change it.
        var builder = new Reports.SeasonReportBuilder(db, kitchenContext, products, batches, estimator, suppliers, seasonInventory, values, employees, timeProvider);
        if (await builder.BuildAsync(season.Id, ct) is { } report)
        {
            Reports.SeasonReportFreezer.Write(db, report, timeProvider.GetUtcNow().UtcDateTime);
            await db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }
}
