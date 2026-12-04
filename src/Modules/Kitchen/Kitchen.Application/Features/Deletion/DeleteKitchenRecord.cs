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
/// KV2-K9 + D11 (production without kitchens): execute a delete. The readiness lock → plan → 409 <c>Delete.TokenRequired</c> without a
/// token → 409 <c>Delete.PlanChanged</c> when the preview's token no longer matches (with the new preview) →
/// <see cref="KitchenDeleteEngine.ExecuteAsync"/>, which refuses (409 <c>Delete.HasDependents</c>) while any record depends on this one
/// - no cascade - and cancels the row's own V3 documents. Lines still closed get their card frozen again.
/// </summary>
internal sealed class DeleteKitchenRecordHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<DeleteKitchenRecordCommand, DeletionResult>
{
    public async Task<Result<DeletionResult>> HandleAsync(DeleteKitchenRecordCommand command, CancellationToken ct = default)
    {
        await KitchenReadinessLock.AcquireAsync(db, ct);
        DeletePlan? plan = await KitchenDeletePlanner.PlanAsync(db, command.Entity, command.Id, ct);
        if (plan is null)
        {
            return DeleteRules.NotFound;
        }

        if (string.IsNullOrWhiteSpace(command.Token))
        {
            return DeleteErrors.TokenRequired with { Extensions = new Dictionary<string, object?> { ["preview"] = await KitchenDeleteEngine.PreviewAsync(db, stock, plan, ct) } };
        }

        if (command.Token != plan.Token)
        {
            return DeleteErrors.PlanChanged with { Extensions = new Dictionary<string, object?> { ["preview"] = await KitchenDeleteEngine.PreviewAsync(db, stock, plan, ct) } };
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
