using BuildingBlocks;
using BuildingBlocks.Messaging;
using FluentValidation;
using Inventory.Contracts;
using Inventory.Contracts.KitchenIssues;
using Inventory.Domain.Errors;
using Inventory.Infrastructure;
using Inventory.Infrastructure.Access;
using Kitchen.Contracts;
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
        Result scope = await WarehouseScopeGuard.EnsureWarehouseWritableAsync(db, warehouseContext, command.WarehouseId, ct);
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

        var issue = Domain.KitchenIssues.KitchenIssue.Create(number, command.WarehouseId, command.KitchenId, command.RequestId, issuedByEmployeeId);

        db.KitchenIssues.Add(issue);
        await db.SaveChangesAsync(ct);
        return Result.Success(issue.Id);
    }
}
