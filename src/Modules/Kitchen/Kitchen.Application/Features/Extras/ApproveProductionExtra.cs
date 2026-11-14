using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Production;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Extras;

internal sealed class ApproveProductionExtraValidator : AbstractValidator<ApproveProductionExtraCommand>
{
    public ApproveProductionExtraValidator() => RuleFor(c => c.Note).MaximumLength(500);
}

/// <summary>EX-3/EX-4: an approver who is not the requester approves; the extra becomes an extra ingredient row of the line
/// (its line must still be open) and readiness runs. Lock order: kitchen row (approval gate) → readiness lock → writes.</summary>
internal sealed class ApproveProductionExtraHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<ApproveProductionExtraCommand>
{
    public async Task<Result> HandleAsync(ApproveProductionExtraCommand command, CancellationToken ct = default)
    {
        ProductionExtra? extra = await db.ProductionExtras.ApplyKitchenApprovalScope(kitchenContext, currentUser).FirstOrDefaultAsync(x => x.Id == command.Id, ct);
        if (extra is null)
        {
            return ExtraErrors.NotFound;
        }

        Result scope = await KitchenApprovalScope.EnsureKitchenApprovalScopeAsync(db, kitchenContext, currentUser, extra.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, extra.KitchenId, ct);
        if (ExtraRules.Employee(currentUser) is not { } me)
        {
            return DomainErrors.IdRequired;
        }

#pragma warning disable AMS0002 // the extra's own line - the approval gate above passed for its kitchen (approvers are org-wide, C1)
        ProductionLine? line = await db.ProductionLines.FirstOrDefaultAsync(l => l.Id == extra.ProductionLineId, ct);
#pragma warning restore AMS0002
        if (line is null || !line.IsOpen)
        {
            return ExtraErrors.OrderNotOpen;
        }

        Result approved = extra.Approve(me, time.GetUtcNow().UtcDateTime, command.Note);
        if (approved.IsFailure)
        {
            return approved;
        }

        Result applied = ExtraRules.Apply(db, extra, line);
        if (applied.IsFailure)
        {
            return applied;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, extra.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
