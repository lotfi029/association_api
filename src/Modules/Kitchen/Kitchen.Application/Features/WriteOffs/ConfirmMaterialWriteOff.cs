using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Kitchen.Contracts;
using Kitchen.Contracts.WriteOffs;
using Kitchen.Domain.Enums;
using Kitchen.Domain.Errors;
using Kitchen.Domain.WriteOffs;
using Kitchen.Infrastructure;
using Kitchen.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Kitchen.Application.Features.WriteOffs;

internal sealed class ConfirmMaterialWriteOffValidator : AbstractValidator<ConfirmMaterialWriteOffCommand>
{
    public ConfirmMaterialWriteOffValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Kitchen.MaterialWriteOffs.Confirm. All-or-nothing: every line's own current
/// <c>KitchenStock</c> quantity is re-checked fresh (never trusted from add-line time) BEFORE any
/// line is decremented, so a shortfall on one line never leaves an earlier line's decrement
/// applied. <see cref="KitchenStockEngine.TryDecrementAsync"/> is still called per line as a
/// concurrency backstop for a movement landing in the gap between the pre-check and the actual
/// decrement - if it ever fires after the pre-check passed, the whole command fails closed rather
/// than applying a partial write-off.</summary>
internal sealed class ConfirmMaterialWriteOffHandler(KitchenDbContext db, IKitchenContext kitchenContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<ConfirmMaterialWriteOffCommand>
{
    public async Task<Result> HandleAsync(ConfirmMaterialWriteOffCommand command, CancellationToken ct = default)
    {
        MaterialWriteOff? writeOff = await db.MaterialWriteOffs.FirstOrDefaultAsync(w => w.Id == command.Id, ct);
        if (writeOff is null)
        {
            return Result.Failure(MaterialWriteOffErrors.NotFound);
        }

        Result scope = await KitchenScopeGuard.EnsureKitchenWritableAsync(db, kitchenContext, writeOff.KitchenId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (writeOff.Status != DocumentStatus.Draft)
        {
            return Result.Failure(MaterialWriteOffErrors.NotDraft);
        }

        List<MaterialWriteOffLine> lines = await db.MaterialWriteOffLines.Where(l => l.WriteOffId == writeOff.Id).ToListAsync(ct);
        if (lines.Count == 0)
        {
            return Result.Failure(MaterialWriteOffErrors.NoItems);
        }

        foreach (MaterialWriteOffLine line in lines)
        {
            decimal available = await db.KitchenStock
                .Where(s => s.KitchenId == writeOff.KitchenId && s.ProductId == line.ProductId
                    && s.SourceBatchId == line.SourceBatchId && s.WarehouseId == line.WarehouseId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            if (available < line.Quantity)
            {
                return Result.Failure(MaterialWriteOffErrors.InsufficientStock);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (MaterialWriteOffLine line in lines)
        {
            bool decremented = await KitchenStockEngine.TryDecrementAsync(
                db, writeOff.KitchenId, line.ProductId, line.SourceBatchId, line.WarehouseId, line.Quantity, ct);
            if (!decremented)
            {
                return Result.Failure(MaterialWriteOffErrors.InsufficientStock);
            }

            KitchenLedgerWriter.Record(
                db, writeOff.KitchenId, line.ProductId, line.SourceBatchId, line.WarehouseId, -line.Quantity,
                KitchenStockTransactionType.WrittenOff, now, nameof(MaterialWriteOff), writeOff.Id, employeeId);
        }

        writeOff.Confirm(employeeId);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
