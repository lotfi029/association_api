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

        foreach (KitchenMaterialReturnLine line in lines)
        {
            decimal available = await db.KitchenStock
                .Where(s => s.KitchenId == materialReturn.KitchenId && s.ProductId == line.ProductId
                    && s.SourceBatchId == line.SourceBatchId && s.WarehouseId == line.WarehouseId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            if (available < line.Quantity)
            {
                return Result.Failure(MaterialReturnErrors.ExceedsAvailable);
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
