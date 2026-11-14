using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Kitchen;
using Kitchen.Application.Features.Production;
using Kitchen.Application.Features.Shared;
using Kitchen.Contracts;
using Kitchen.Contracts.Production;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Lines;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Lines;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Lines;

internal sealed class CloseShortProductionLineValidator : AbstractValidator<CloseShortProductionLineCommand>
{
    public CloseShortProductionLineValidator()
    {
        RuleFor(c => c.Reason).NotEmpty().WithMessage("سبب الإغلاق الناقص مطلوب.").MaximumLength(500);
        RuleFor(c => c.Dispositions).Must(d => d is null || d.Count <= 200);
    }
}

/// <summary>PQ-6: close a line short with a reason - the same close-out of its materials (KM-5), ClosedShort, the card frozen.
/// Lock order: kitchen row → readiness lock → the contract's writes.</summary>
internal sealed class CloseShortProductionLineHandler(
    KitchenDbContext db, IKitchenContext kitchenContext, IKitchenStockPosting stock, IPurchaseOrderDirectory purchaseOrders, ICurrentUser currentUser,
    TimeProvider time) : ICommandHandler<CloseShortProductionLineCommand, ProductionLineSummary>
{
    public async Task<Result<ProductionLineSummary>> HandleAsync(CloseShortProductionLineCommand command, CancellationToken ct = default)
    {
        ProductionLine? line = await db.ProductionLines.ApplyKitchenScope(kitchenContext).FirstOrDefaultAsync(l => l.Id == command.LineId, ct);
        if (line is null)
        {
            return LineErrors.NotFound;
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, line.KitchenId, ct);
        if (scope.IsFailure)
        {
            return scope.Error;
        }

        await KitchenReadinessLock.AcquireAsync(db, line.KitchenId, ct);
        if (!line.IsOpen)
        {
            return LineErrors.NotOpen;
        }

        DateTime now = time.GetUtcNow().UtcDateTime;
        Result disposed = await LineClosing.DisposeAsync(db, stock, line, command.Dispositions, Guid.TryParse(currentUser.UserId, out Guid e) ? e : null, now, ct);
        if (disposed.IsFailure)
        {
            return disposed.Error;
        }

        Result closed = line.CloseShort(command.Reason, now);
        if (closed.IsFailure)
        {
            return closed.Error;
        }

        await LineClosing.FreezeAsync(db, kitchenContext, stock, purchaseOrders, line, now, ct);
        await db.SaveChangesAsync(ct);
        await LineReadiness.RefreshAsync(db, stock, purchaseOrders, line.KitchenId, ct);
        await db.SaveChangesAsync(ct);
        return CostVisibility.Redact((await ProductionReads.LinesAsync(db, kitchenContext, db.ProductionLines.Where(l => l.Id == line.Id), ct))[0], CostVisibility.Visible(currentUser));
    }
}
