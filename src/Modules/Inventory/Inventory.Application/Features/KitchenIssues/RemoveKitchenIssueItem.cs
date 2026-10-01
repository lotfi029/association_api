using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Enums;
using Inventory.Domain.Errors;
using Inventory.Domain.KitchenIssues;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenIssues;

internal sealed class RemoveKitchenIssueItemValidator : AbstractValidator<RemoveKitchenIssueItemCommand>
{
    public RemoveKitchenIssueItemValidator() => RuleFor(c => c.Id).NotEmpty();
}

/// <summary>Inventory.KitchenIssues.Create. A real hard delete, the same deliberate BR-007
/// exception as a Draft distribution/receipt line - nothing has happened to it yet, no stock
/// movement.</summary>
internal sealed class RemoveKitchenIssueItemHandler(InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser) : ICommandHandler<RemoveKitchenIssueItemCommand>
{
    public async Task<Result> HandleAsync(RemoveKitchenIssueItemCommand command, CancellationToken ct = default)
    {
        KitchenIssueItem? item = await db.KitchenIssueItems.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (item is null)
        {
            return Result.Failure(KitchenIssueErrors.ItemNotFound);
        }

        KitchenIssue? issue = await db.KitchenIssues.FirstOrDefaultAsync(i => i.Id == item.IssueId, ct);
        if (issue is null)
        {
            return Result.Failure(KitchenIssueErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, issue.WarehouseId, InventoryPermissions.KitchenIssues.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (issue.Status != KitchenIssueStatus.Draft)
        {
            return Result.Failure(KitchenIssueErrors.NotDraft);
        }

        db.KitchenIssueItems.Remove(item);
        // INV-FIX-1/H9: bump the header's own xmin so a Confirm racing this line removal sees a concurrency conflict.
        issue.MarkLinesChanged();
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
