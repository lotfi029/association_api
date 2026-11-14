using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Lines;
using Kitchen.Contracts;
using Kitchen.Contracts.Deletion;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Deletion;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Deletion;

internal sealed class DeleteKitchenRecordValidator : AbstractValidator<DeleteKitchenRecordCommand>
{
    public DeleteKitchenRecordValidator() => RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الحذف مطلوب.").MaximumLength(500);
}

/// <summary>
/// KV2-K9 (BRD §19.1 step 3, plan §C.4): execute a delete. The root in scope (404) and its kitchen writable (inactive allowed) →
/// the readiness lock → re-plan (409 <c>Delete.PlanChanged</c> when the preview's token no longer matches, with the new preview) →
/// a cascade needs <c>cascade: true</c> (409 <c>Delete.CascadeRequired</c>, with the preview) → posted effects need
/// <c>Kitchen.Delete.WithEffects</c> (403) → a closed season needs <c>Kitchen.Delete.ClosedSeason</c> (403) →
/// <see cref="KitchenDeleteEngine.ExecuteAsync"/> → lines still closed get their card frozen again.
/// </summary>
internal sealed class DeleteKitchenRecordHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<DeleteKitchenRecordCommand, DeletionResult>
{
    public async Task<Result<DeletionResult>> HandleAsync(DeleteKitchenRecordCommand command, CancellationToken ct = default)
    {
        DeletePlan? first = await KitchenDeletePlanner.PlanAsync(db, command.Entity, command.Id, ct);
        if (first is null)
        {
            return DeleteRules.NotFound;
        }

        if (first.KitchenId != Guid.Empty)
        {
            Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, first.KitchenId, ct, allowInactive: true);
            if (scope.IsFailure)
            {
                return scope.Error;
            }
        }

        await KitchenReadinessLock.AcquireAsync(db, first.KitchenId, ct);
        DeletePlan? plan = await KitchenDeletePlanner.PlanAsync(db, command.Entity, command.Id, ct);
        if (plan is null)
        {
            return DeleteRules.NotFound;
        }

        if (command.Token is { } token && token != plan.Token)
        {
            return DeleteErrors.PlanChanged with { Extensions = new Dictionary<string, object?> { ["preview"] = await KitchenDeleteEngine.PreviewAsync(db, stock, plan, ct) } };
        }

        if (plan.Cascades && !command.Cascade)
        {
            return DeleteErrors.CascadeRequired with { Extensions = new Dictionary<string, object?> { ["preview"] = await KitchenDeleteEngine.PreviewAsync(db, stock, plan, ct) } };
        }

        if (plan.WithEffects && !currentUser.HasPermission(KitchenPermissions.Delete.WithEffects))
        {
            return DeleteErrors.WithEffectsRequired;
        }

        if (await db.Seasons.ApplyKitchenScope(kitchenContext).AnyAsync(s => plan.Seasons.Contains(s.Id) && s.Status == Domain.Enums.SeasonStatus.Closed, ct)
            && !currentUser.HasPermission(KitchenPermissions.Delete.ClosedSeason))
        {
            return DeleteErrors.SeasonClosed;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        Result<DeleteOutcome> outcome = await KitchenDeleteEngine.ExecuteAsync(
            db, stock, purchaseOrders, plan, command.Reason, Guid.TryParse(currentUser.UserId, out Guid e) ? e : null, now, ct);
        if (outcome.IsFailure)
        {
            return outcome.Error;
        }

        foreach (Guid lineId in outcome.Value!.RefreezeLines)
        {
            ProductionLine line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstAsync(l => l.Id == lineId, ct);
            await LineClosing.FreezeAsync(db, kitchenContext, stock, purchaseOrders, line, now, ct);
        }

        await db.SaveChangesAsync(ct);
        return new DeletionResult(outcome.Value.Log.Id, plan.Entity, plan.Number, plan.RowCount, outcome.Value.CancelledDocuments);
    }
}
