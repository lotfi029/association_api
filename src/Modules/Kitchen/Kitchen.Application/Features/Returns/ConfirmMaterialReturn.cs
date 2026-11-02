using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Kitchen.Contracts.Returns;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.Returns;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Kitchen.Infrastructure.Production;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.Returns;

internal sealed class ConfirmMaterialReturnValidator : AbstractValidator<ConfirmMaterialReturnCommand>
{
    public ConfirmMaterialReturnValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialReturns.Confirm. Every line's own current <c>KitchenStock</c> quantity
/// is re-checked fresh (never trusted from add-line time) and conditionally decremented under R6's
/// own key - that row's quantity is the cap, no received-minus-returned history arithmetic needed.
/// Writes a <c>Returned</c> ledger row per line and enqueues <c>MaterialsReturnedFromKitchen</c> in
/// the SAME save - the second cross-module integration event this codebase publishes.</summary>
internal sealed class ConfirmMaterialReturnHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmMaterialReturnCommand>
{
    public async Task<Result> HandleAsync(ConfirmMaterialReturnCommand command, CancellationToken ct = default)
    {
        KitchenMaterialReturn? materialReturn = await db.KitchenMaterialReturns.FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (materialReturn is null)
        {
            return Result.Failure(MaterialReturnErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, materialReturn.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (materialReturn.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MaterialReturnErrors.NotDraft);
        }

        List<KitchenMaterialReturnLine> lines = await db.KitchenMaterialReturnLines.Where(l => l.ReturnId == materialReturn.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure(MaterialReturnErrors.NoItems);
        }

        // RV4 (KIT-M1): the readiness lock first (FIX-6 n2's order: every stock-moving path that can race a
        // readiness pass takes it before its first write), so the reservation read below can't be overtaken.
        await KitchenReadinessLock.AcquireAsync(db, materialReturn.KitchenId, ct);

        DateOnly today = OrganizationCalendar.Today(timeProvider);
        List<(Guid ProductId, decimal Quantity)> inDateTakes = [];
        foreach (KitchenMaterialReturnLine line in lines)
        {
            var lot = await db.KitchenStock
                .Where(s => s.KitchenId == materialReturn.KitchenId && s.ProductId == line.ProductId
                    && s.SourceBatchId == line.SourceBatchId && s.WarehouseId == line.WarehouseId)
                .Select(s => new { s.Quantity, s.ExpiryDate })
                .FirstOrDefaultAsync(ct);

            if ((lot?.Quantity ?? 0) < line.Quantity)
            {
                return Result.Failure(MaterialReturnErrors.ExceedsAvailable);
            }

            if (lot!.ExpiryDate is null || lot.ExpiryDate >= today)
            {
                inDateTakes.Add((line.ProductId, line.Quantity));
            }
        }

        // RV4 (KIT-M1): an in-date lot may be holding a Ready order's reservation (SE-A2 R1 / FIX-1 A4) - taking
        // it would leave that order unproducible. Refused (409), never demoting (S1). Expired lots are never
        // reserved, so they stay freely writable-off / returnable.
        if (inDateTakes.Count > 0)
        {
            KitchenFreeStockSnapshot free = await KitchenFreeStock.ReadAsync(db, materialReturn.KitchenId, [], today, ct);
            if (inDateTakes.GroupBy(t => t.ProductId).Any(g => g.Sum(t => t.Quantity) > free.Free(g.Key)))
            {
                return Result.Failure(KitchenErrors.StockReserved);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<MaterialsReturnedFromKitchenLine> eventLines = [];

        foreach (KitchenMaterialReturnLine line in lines)
        {
            bool decremented = await KitchenStockEngine.TryDecrementAsync(
                db, materialReturn.KitchenId, line.ProductId, line.SourceBatchId, line.WarehouseId, line.Quantity, ct);
            if (!decremented)
            {
                return Result.Failure(MaterialReturnErrors.ExceedsAvailable);
            }

            KitchenLedgerWriter.Record(
                db, materialReturn.KitchenId, line.ProductId, line.SourceBatchId, line.WarehouseId, -line.Quantity,
                KitchenStockTransactionType.Returned, now, nameof(KitchenMaterialReturn), materialReturn.Id, employeeId);

            eventLines.Add(new MaterialsReturnedFromKitchenLine(line.WarehouseId, line.ProductId, line.SourceBatchId, line.Quantity));
        }

        materialReturn.Confirm();


        db.Outbox().Enqueue(new MaterialsReturnedFromKitchen(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), materialReturn.Id, materialReturn.Number, materialReturn.KitchenId, eventLines));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
