using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.Distribution;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.Stock;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.Distribution;

internal sealed class CancelDistributionValidator : AbstractValidator<CancelDistributionCommand>
{
    public CancelDistributionValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.Distributions.Cancel. FR-DST-010: mandatory reason, reversing transactions
/// returning goods to the batches they came from - the same shape as N6's receipt cancellation,
/// with no "already moved on" concept here (a distribution's own goods leave the warehouse
/// entirely; there is nothing further downstream that could have consumed them the way a receipt's
/// stock can be re-distributed before it is cancelled).</summary>
internal sealed class CancelDistributionHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<CancelDistributionCommand>
{
    public async Task<Result> HandleAsync(CancelDistributionCommand command, CancellationToken ct = default)
    {
        Domain.Distribution.Distribution? distribution = await db.Distributions.FirstOrDefaultAsync(d => d.Id == command.Id, ct);
        if (distribution is null)
        {
            return Result.Failure(DistributionErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, distribution.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (distribution.Status != DistributionStatus.Confirmed)
        {
            return Result.Failure(DistributionErrors.NotConfirmed);
        }

        List<StockTransaction> original = await db.StockTransactions
            .Where(t => t.SourceDocumentType == nameof(Domain.Distribution.Distribution) && t.SourceDocumentId == distribution.Id && t.TransactionType == StockTransactionType.Distribution)
            .ToListAsync(ct);

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;

        foreach (StockTransaction transaction in original)
        {
            await StockEngine.IncrementAsync(db, transaction.ProductId, transaction.WarehouseId, transaction.BatchId, -transaction.Quantity, ct);
            StockTransactionWriter.Reverse(db, transaction, now, employeeId);
        }

        distribution.Cancel(command.Reason);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
