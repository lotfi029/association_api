using BuildingBlocks;
using BuildingBlocks.Allocation;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Domain.Products;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenIssues;

internal sealed class AddKitchenIssueItemValidator : AbstractValidator<AddKitchenIssueItemCommand>
{
    public AddKitchenIssueItemValidator()
    {
        RuleFor(c => c.IssueId).NotEmpty();
        RuleFor(c => c.ProductId).NotEmpty();
        RuleFor(c => c.Quantity).GreaterThan(0);
    }
}

/// <summary>Inventory.KitchenIssues.Create (line management is part of editing a Draft, matching
/// N8's own Receipts/Returns/Adjustments asymmetry - there is no separate <c>.Update</c> permission
/// on this document type). FEFO at add-time (<see cref="BatchAllocator"/>), or an explicit
/// <see cref="AddKitchenIssueItemCommand.OverrideBatchId"/> (<c>Inventory.Batches.OverrideAllocation</c>) -
/// mirrors <c>AddDistributionItemHandler</c> exactly, minus the Need dimension this document has
/// none of.</summary>
internal sealed class AddKitchenIssueItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser, TimeProvider timeProvider)
    : ICommandHandler<AddKitchenIssueItemCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> HandleAsync(AddKitchenIssueItemCommand command, CancellationToken ct = default)
    {
        KitchenIssue? issue = await db.KitchenIssues.FirstOrDefaultAsync(i => i.Id == command.IssueId, ct);
        if (issue is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, issue.WarehouseId, InventoryPermissions.KitchenIssues.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(scope.Error);
        }

        if (issue.Status != KitchenIssueStatus.Draft)
        {
            return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.NotDraft);
        }

        Product? product = await db.Products.FirstOrDefaultAsync(p => p.Id == command.ProductId, ct);
        if (product is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.ProductNotFound);
        }

        // LR (D12, D-L13: kitchen stores are not main warehouses): a lendable product is only lent - never in this document.
        if (product.IsLendable)
        {
            return Result.Failure<IReadOnlyList<Guid>>(ProductErrors.IsLendable);
        }

        bool allowsFractions = await db.UnitsOfMeasure
            .Where(u => u.Id == product.UnitOfMeasureId)
            .Select(u => u.AllowsFractions)
            .FirstOrDefaultAsync(ct);

        if (!allowsFractions && command.Quantity != Math.Truncate(command.Quantity))
        {
            return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.QuantityMustBeInteger);
        }

        DateOnly asOf = OrganizationCalendar.Today(timeProvider);
        List<KitchenIssueItem> created;

        if (command.OverrideBatchId is { } overrideBatchId)
        {
            if (!currentUser.HasPermission(InventoryPermissions.Batches.OverrideAllocation))
            {
                return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.OverrideAllocationNotPermitted);
            }

            bool batchBelongsToProduct = await db.ProductBatches.AnyAsync(b => b.Id == overrideBatchId && b.ProductId == command.ProductId, ct);
            if (!batchBelongsToProduct)
            {
                return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.BatchNotFound);
            }

            Result<KitchenIssueItem> lineResult = KitchenIssueItem.Create(issue.Id, command.ProductId, overrideBatchId, command.Quantity, isBatchOverridden: true).AddTo(db.KitchenIssueItems);
            if (lineResult.IsFailure)
            {
                return lineResult.Error;
            }

            KitchenIssueItem line = lineResult.Value!;
            created = [line];
        }
        else
        {
            List<BatchAllocationCandidate> candidates = await db.Stock
                .Where(s => s.ProductId == command.ProductId && s.WarehouseId == issue.WarehouseId && s.Quantity > 0)
                .Join(db.ProductBatches, s => s.BatchId, b => b.Id, (s, b) => new BatchAllocationCandidate(b.Id, b.ExpiryDate, DateOnly.FromDateTime(b.CreatedAtUtc), s.Quantity))
                .ToListAsync(ct);

            AllocationResult allocation = BatchAllocator.Allocate(candidates, command.Quantity, asOf);
            if (!allocation.IsSufficient)
            {
                return Result.Failure<IReadOnlyList<Guid>>(KitchenIssueErrors.InsufficientStock);
            }

            Result<List<KitchenIssueItem>> createdResult = allocation.Lines.Select(line => KitchenIssueItem.Create(issue.Id, command.ProductId, line.BatchId, line.Quantity)).Collect();
            if (createdResult.IsFailure)
            {
                return createdResult.Error;
            }

            created = createdResult.Value!;
            db.KitchenIssueItems.AddRange(created);
        }

        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line add sees a concurrency conflict.
        issue.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success<IReadOnlyList<Guid>>([.. created.Select(i => i.Id)]);
    }
}
