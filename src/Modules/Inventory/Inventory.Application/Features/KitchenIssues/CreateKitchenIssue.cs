using BuildingBlocks;
using BuildingBlocks.Messaging;
using BuildingBlocks.Persistence;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
using Microsoft.EntityFrameworkCore;
using SharedKernel;

namespace Inventory.Application.Features.KitchenIssues;

internal sealed class CreateKitchenIssueValidator : AbstractValidator<CreateKitchenIssueCommand>
{
    public CreateKitchenIssueValidator()
    {
        RuleFor(c => c.WarehouseId).NotEmpty();
        RuleFor(c => c.KitchenId).NotEmpty();
    }
}

/// <summary>Inventory.KitchenIssues.Create. Header only, Draft - lines are added separately
/// (mirrors <c>CreateDistributionHandler</c>). Checks the kitchen through <see cref="IKitchenDirectory"/>
/// and, when <see cref="CreateKitchenIssueCommand.RequestId"/> is given, that the request belongs to
/// this same kitchen and is still open (Submitted or PartiallyIssued) - re-verified again at
/// Confirm (H9/C11's own "never trust draft-time state").</summary>
internal sealed class CreateKitchenIssueHandler(
    InventoryDbContext db, IWarehouseContext warehouseContext, ICurrentUser currentUser,
    IKitchenDirectory kitchenDirectory, IKitchenRequestReader requestReader)
    : ICommandHandler<CreateKitchenIssueCommand, Guid>
{
    public async Task<Result<Guid>> HandleAsync(CreateKitchenIssueCommand command, CancellationToken ct = default)
    {
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, currentUser, command.WarehouseId, InventoryPermissions.KitchenIssues.Create, ct);
        if (scope.IsFailure)
        {
            return Result.Failure<Guid>(scope.Error);
        }

        IReadOnlyList<KitchenRef> kitchens = await kitchenDirectory.GetAsync([command.KitchenId], ct);
        KitchenRef? kitchen = kitchens.Count > 0 ? kitchens[0] : null;
        if (kitchen is null)
        {
            return Result.Failure<Guid>(KitchenIssueErrors.KitchenNotFound);
        }

        if (!kitchen.IsActive)
        {
            return Result.Failure<Guid>(KitchenIssueErrors.KitchenInactive);
        }

        // KS-A1 (S5): a kitchen with at least one active kitchen store issues only from its own
        // store(s); a kitchen without one keeps today's behaviour (a main warehouse) - never another
        // kitchen's store.
        List<Guid> ownStores = await db.Warehouses
            .Where(w => w.KitchenId == command.KitchenId && w.IsActive)
            .Select(w => w.Id)
            .ToListAsync(ct);
        Guid? warehouseKitchenId = await db.Warehouses.Where(w => w.Id == command.WarehouseId).Select(w => w.KitchenId).FirstOrDefaultAsync(ct);
        bool allowed = ownStores.Count > 0 ? ownStores.Contains(command.WarehouseId) : warehouseKitchenId is null;
        if (!allowed)
        {
            return Result.Failure<Guid>(KitchenIssueErrors.WarehouseNotKitchenStore);
        }

        if (command.RequestId is { } requestId)
        {
            IReadOnlyList<MaterialRequestSnapshot> requests = await requestReader.GetAsync([requestId], ct);
            MaterialRequestSnapshot? request = requests.Count > 0 ? requests[0] : null;
            if (request is null)
            {
                return Result.Failure<Guid>(KitchenIssueErrors.RequestNotFound);
            }

            if (request.KitchenId != command.KitchenId)
            {
                return Result.Failure<Guid>(KitchenIssueErrors.RequestKitchenMismatch);
            }

            if (request.Status is not ("Submitted" or "PartiallyIssued"))
            {
                return Result.Failure<Guid>(KitchenIssueErrors.RequestNotOpen);
            }
        }

        string number = await DocumentNumbering.NextAsync(db, "kis_number_seq", "KIS", 6, ct);
        var issuedByEmployeeId = Guid.Parse(currentUser.UserId!);

        Result<Domain.KitchenIssues.KitchenIssue> issueResult = Domain.KitchenIssues.KitchenIssue.Create(number, command.WarehouseId, command.KitchenId, command.RequestId, issuedByEmployeeId).AddTo(db.KitchenIssues);
        if (issueResult.IsFailure)
        {
            return issueResult.Error;
        }

        Domain.KitchenIssues.KitchenIssue issue = issueResult.Value!;

        await db.SaveChangesAsync(ct);
        return Result.Success(issue.Id);
    }
}
