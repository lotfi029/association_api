using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class RemoveDistributionItemValidator : AbstractValidator<RemoveDistributionItemCommand>
{
    public RemoveDistributionItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.Distributions.Update. A real hard delete, the same deliberate BR-007
/// exception as a Draft receipt line (N6) - nothing has happened to it yet, no stock movement.</summary>
internal sealed class RemoveDistributionItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<RemoveDistributionItemCommand>
{
    public async Task<Result> HandleAsync(RemoveDistributionItemCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.DistributionItem? item = await db.DistributionItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(DistributionErrors.ItemNotFound);
        }

        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == item.DistributionId, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Draft)
        {
            return Result.Failure(DistributionErrors.NotDraft);
        }

        db.DistributionItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line removal sees a concurrency conflict.
        distribution.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
