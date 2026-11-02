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

internal sealed class CancelKitchenIssueValidator : AbstractValidator<CancelKitchenIssueCommand>
{
    public CancelKitchenIssueValidator()
    {
        RuleFor(c => c.Id).NotEmpty();
        RuleFor(c => c.Reason).NotEmpty().MaximumLength(500);
    }
}

/// <summary>Inventory.KitchenIssues.Cancel. Draft-only (K0's own plan text: "Draft cancel") -
/// unlike Distribution's Confirmed-cancel, nothing has moved stock yet at Draft, so there is no
/// reversing transaction to write.</summary>
internal sealed class CancelKitchenIssueHandler(InventoryDbContext db, IWarehouseContext warehouseContext) : ICommandHandler<CancelKitchenIssueCommand>
{
    public async Task<Result> HandleAsync(CancelKitchenIssueCommand command, CancellationToken ct = default)
    {
        KitchenIssue? issue = await db.KitchenIssues.FirstOrDefaultAsync(i => i.Id == command.Id, ct);
        if (issue is null)
        {
            return Result.Failure(KitchenIssueErrors.NotFound);
        }

        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, issue.WarehouseId, ct);
        if (scope.IsFailure)
        {
            return Result.Failure(scope.Error);
        }

        if (issue.Status != KitchenIssueStatus.Draft)
        {
            return Result.Failure(KitchenIssueErrors.NotDraft);
        }

        Result cancelResult = issue.Cancel(command.Reason);
        if (cancelResult.IsFailure)
        {
            return cancelResult.Error;
        }

        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
