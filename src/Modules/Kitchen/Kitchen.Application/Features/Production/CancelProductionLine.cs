using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Domain.Requests;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Production;

internal sealed class CancelProductionLineValidator : AbstractValidator<CancelProductionLineCommand>
{
    public CancelProductionLineValidator() => RuleFor(c => c.Reason).MaximumLength(500);
}

/// <summary>PQ-5/PQ-6: cancel a line that has not run. Anything it still retains is released to the store's shared stock
/// (<c>Released</c> movements, SU-6); readiness runs for the kitchen (its claim on shared stock is gone).</summary>
internal sealed class CancelProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, TimeProvider time)
    : ICommandHandler<CancelProductionLineCommand>
{
    public async Task<Result> HandleAsync(CancelProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.Id, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        DateTime now = time.GetUtcNow().UtcDateTime;
        Result cancelled = await LineCancel.CancelAsync(db, stock, purchaseOrders, line, command.Reason, now, ct);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await RequestCostSheets.TryFreezeAsync(db, stock, line.RequestId, now, ct);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

/// <summary>KV2-RV (27): the one way a line is cancelled - by its own command or with its season. Whatever it retains is released
/// to shared stock (SU-6) and its requests that can still be stopped are cancelled; the caller holds the readiness lock and runs
/// readiness after saving.</summary>
internal static class LineCancel
{
#pragma warning disable AMS0002 // the line's own requests; every caller loaded the line through ApplyKitchenScope and its write gate
    public static async Task<Result> CancelAsync(
        KitchenDbContext db, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ProductionLine line, string? reason, DateTime now, CancellationToken ct)
    {
        Result cancelled = line.Cancel(reason, now);
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        foreach (LineItemBalance b in (await LineMaterials.BalancesAsync(db, [line.Id], ct)).Where(b => b.Retained > 0))
        {
            Result<LineMaterialMovement> released = LineMaterialMovement.Create(
                line.Id, line.KitchenId, b.ItemId, LineMaterialKind.Released, b.Retained, 0, null, null, nameof(ProductionLine), line.Id, now);
            if (released.IsFailure)
            {
                return released.Error;
            }

            db.LineMaterialMovements.Add(released.Value!);
        }

        // KV2-RV (15): the line's requests that can still be stopped are cancelled with it; one already on its way stays and its
        // arrival is released to shared stock (ReceiveKitchenTransfer, PurchaseOrderReceived).
        foreach (MaterialRequest request in await db.MaterialRequests
            .Where(r => r.LineId == line.Id && (r.Status == MaterialRequestStatus.Draft || r.Status == MaterialRequestStatus.Submitted)).ToListAsync(ct))
        {
            _ = await MaterialRequestCancel.CancelAsync(db, stock, purchaseOrders, request, reason, ct);
        }

        return Result.Success();
    }
#pragma warning restore AMS0002
}
