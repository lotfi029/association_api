using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Outbox;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Batches;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Warehouses;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Inventory.Infrastructure.Lendings;
using Kitchen.Contracts;
using Kitchen.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenIssues;

internal sealed class ConfirmKitchenIssueValidator : AbstractValidator<ConfirmKitchenIssueCommand>
{
    public ConfirmKitchenIssueValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.KitchenIssues.Confirm. An exact copy of <c>ConfirmDistributionHandler</c>'s
/// own H9/C11/R2 shape, minus the Need/entitlement dimension this document has none of: writable
/// check, every gate re-verified fresh against CURRENT state (never trusted from Draft/add-item
/// time), FEFO re-run grouped by product for lines that were not explicitly overridden, conditional
/// decrement, one <c>StockTransaction</c> per line (<see cref="StockTransactionType.KitchenIssue"/>),
/// and <c>Outbox().Enqueue(MaterialsIssuedToKitchen)</c> in the SAME <c>SaveChangesAsync</c> - the
/// first real cross-module integration event this codebase publishes.</summary>
internal sealed class ConfirmKitchenIssueHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider,
    IKitchenDirectory kitchenDirectory, IKitchenRequestReader requestReader)
    : ICommandHandler<ConfirmKitchenIssueCommand>
{
    public async Task<Result> HandleAsync(ConfirmKitchenIssueCommand command, CancellationToken ct = default)
    {
        KitchenIssue? issue = await db.KitchenIssues.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (issue is null)
        {
            return Result.Failure(KitchenIssueErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, issue.WarehouseId, InventoryPermissions.KitchenIssues.Confirm, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (issue.Status != KitchenIssueStatus.Draft)
        {
            return Result.Failure(KitchenIssueErrors.NotDraft);
        }

        List<KitchenIssueItem> items = await db.KitchenIssueItems.Where(i => i.IssueId == issue.Id).ToListAsync(ct);
        if (items.Count == 0)
        {
            return Result.Failure(KitchenIssueErrors.NoItems);
        }

        // LR-FIX-1 (D12): a line added before the product became lendable is refused here too.
        if (await LendableStockGap.AnyLendableAsync(db, [.. items.Select(i => i.ProductId)], ct))
        {
            return Result.Failure(ProductErrors.IsLendable);
        }

        // #1 Kitchen active.
        IReadOnlyList<KitchenRef> kitchens = await kitchenDirectory.GetAsync([issue.KitchenId], ct);
        KitchenRef? kitchen = kitchens.Count > 0 ? kitchens[0] : null;
        if (kitchen is null)
        {
            return Result.Failure(KitchenIssueErrors.KitchenNotFound);
        }

        if (!kitchen.IsActive)
        {
            return Result.Failure(KitchenIssueErrors.KitchenInactive);
        }

        // #2 Warehouse active (scope already checked above).
        Warehouse? warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.Id == issue.WarehouseId, ct);
        if (warehouse is null || !warehouse.IsActive)
        {
            return Result.Failure(KitchenIssueErrors.WarehouseInactive);
        }

        // #3 Every product active.
        Guid[] productIds = [.. items.Select(i => i.ProductId).Distinct()];
        int activeProductCount = await db.Products.CountAsync(p => productIds.Contains(p.Id) && p.IsActive, ct);
        if (activeProductCount != productIds.Length)
        {
            return Result.Failure(KitchenIssueErrors.ProductInactive);
        }

        // #4 K0 disagreement 8/H9: re-check the source request's own state fresh, never trusted
        // from Create time - state can drift (a KitchenManager rejects/closes it) between drafting
        // this issue and confirming it.
        if (issue.RequestId is { } requestId)
        {
            IReadOnlyList<MaterialRequestSnapshot> requests = await requestReader.GetAsync([requestId], ct);
            MaterialRequestSnapshot? request = requests.Count > 0 ? requests[0] : null;
            if (request is null)
            {
                return Result.Failure(KitchenIssueErrors.RequestNotFound);
            }

            if (request.KitchenId != issue.KitchenId)
            {
                return Result.Failure(KitchenIssueErrors.RequestKitchenMismatch);
            }

            if (request.Status is not ("Submitted" or "PartiallyIssued"))
            {
                return Result.Failure(KitchenIssueErrors.RequestNotOpen);
            }
        }

        // INV-FIX-7/R2's own shape, ported: re-run FEFO against CURRENT stock for every
        // non-overridden line, grouped by product - the draft's own batch choices are advisory
        // only. An overridden line (Inventory.Batches.OverrideAllocation) is left exactly as the
        // caller chose it, but its own consumption is subtracted from its batch's available
        // quantity before FEFO runs.
        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        foreach (IGrouping<Guid, KitchenIssueItem> productGroup in items.Where(i => !i.IsBatchOverridden).GroupBy(i => i.ProductId).ToList())
        {
            Guid productId = productGroup.Key;
            decimal requestedTotal = productGroup.Sum(i => i.Quantity);

            List<BatchAllocationCandidate> candidates = await db.Stock
                .Where(s => s.ProductId == productId && s.WarehouseId == issue.WarehouseId && s.Quantity > 0)
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            var overriddenConsumption = items
                .Where(i => i.IsBatchOverridden && i.ProductId == productId)
                .GroupBy(i => i.BatchId)
                .ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));

            List<BatchAllocationCandidate> adjustedCandidates =
                [.. candidates.Select(c => overriddenConsumption.TryGetValue(c.BatchId, out decimal consumed)
                    ? c with { AvailableQuantity = c.AvailableQuantity - consumed }
                    : c)];

            AllocationResult allocation = BatchAllocator.Allocate(adjustedCandidates, requestedTotal, asOf);
            if (!allocation.IsSufficient)
            {
                return Result.Failure(KitchenIssueErrors.InsufficientStockForReallocation(productId, allocation.ShortfallQuantity));
            }

            Result<List<KitchenIssueItem>> reallocatedResult = allocation.Lines.Select(line => KitchenIssueItem.Create(issue.Id, productId, line.BatchId, line.Quantity)).Collect();
            if (reallocatedResult.IsFailure)
            {
                return reallocatedResult.Error;
            }

            List<KitchenIssueItem> reallocated = reallocatedResult.Value!;

            db.KitchenIssueItems.RemoveRange(productGroup);
            db.KitchenIssueItems.AddRange(reallocated);

            items.RemoveAll(i => productGroup.Contains(i));
            items.AddRange(reallocated);
        }

        // #5/#6 sufficient stock, no expired batch - re-verified fresh, aggregated per
        // (ProductId, BatchId) rather than per line.
        foreach (IGrouping<(Guid ProductId, Guid BatchId), KitchenIssueItem> batchGroup in items.GroupBy(i => (i.ProductId, i.BatchId)))
        {
            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == batchGroup.Key.BatchId, ct);
            if (batch is null)
            {
                return Result.Failure(KitchenIssueErrors.BatchNotFound);
            }

            if (batch.ExpiryDate is { } expiry && expiry < asOf)
            {
                return Result.Failure(KitchenIssueErrors.BatchExpired);
            }

            decimal available = await db.Stock
                .Where(s => s.ProductId == batchGroup.Key.ProductId && s.WarehouseId == issue.WarehouseId && s.BatchId == batchGroup.Key.BatchId)
                .Select(s => s.Quantity)
                .FirstOrDefaultAsync(ct);

            decimal requested = batchGroup.Sum(i => i.Quantity);
            if (available < requested)
            {
                return Result.Failure(KitchenIssueErrors.InsufficientStock);
            }
        }

        var employeeId = Guid.Parse(currentUser.UserId!);
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        List<MaterialsIssuedToKitchenLine> eventLines = [];

        foreach (KitchenIssueItem item in items)
        {
            bool decremented = await StockEngine.TryDecrementAsync(db, item.ProductId, issue.WarehouseId, item.BatchId, item.Quantity, ct);
            if (!decremented)
            {
                return Result.Failure(KitchenIssueErrors.InsufficientStock);
            }

            StockTransactionWriter.Record(
                db, item.ProductId, issue.WarehouseId, item.BatchId, -item.Quantity, StockTransactionType.KitchenIssue,
                now, nameof(KitchenIssue), issue.Id, employeeId);

            ProductBatch? batch = await db.ProductBatches.FirstOrDefaultAsync(b => b.Id == item.BatchId, ct);
            eventLines.Add(new MaterialsIssuedToKitchenLine(item.ProductId, item.BatchId, batch?.BatchNumber, batch?.ExpiryDate, batch?.UnitValue, item.Quantity));
        }

        issue.Confirm();

        db.Outbox().Enqueue(new MaterialsIssuedToKitchen(
            Guid.CreateVersion7(), timeProvider.GetUtcNow(), issue.Id, issue.Number, issue.KitchenId, issue.WarehouseId, issue.RequestId, eventLines));

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
